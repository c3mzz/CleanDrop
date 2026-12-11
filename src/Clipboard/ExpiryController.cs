using System;
using System.Windows.Forms;
using CleanDrop.Config;

namespace CleanDrop.ClipboardGuard
{
    public enum ExpiryGuardState
    {
        Idle = 0,
        ArmedTimeout = 1,
        ArmedPaste = 2,
        Paused = 3,
        Pinned = 4
    }

    public class ExpiryController : IDisposable
    {
        private readonly ClipboardMonitor _monitor;
        private readonly PasteHook _pasteHook;
        private readonly AuditLogger _logger;
        private readonly System.Windows.Forms.Timer _tickTimer;
        private readonly System.Windows.Forms.Timer _pasteGraceTimer;

        private AppConfig _config;
        private ExpiryGuardState _state;
        private DateTime _expireAtUtc;
        private DateTime _pauseUntilUtc;
        private int _pasteCount;
        private string _activeSummary;
        private uint _activeSequence;
        private bool _disposed;

        public event Action StateChanged;
        public event Action<string> ClipboardExpired;

        public ExpiryGuardState State
        {
            get { return _state; }
        }

        public string ActiveSummary
        {
            get { return _activeSummary; }
        }

        public uint ActiveSequence
        {
            get { return _activeSequence; }
        }

        public int PasteCount
        {
            get { return _pasteCount; }
        }

        public int RemainingSeconds
        {
            get
            {
                if (_state == ExpiryGuardState.ArmedTimeout)
                {
                    double rem = (_expireAtUtc - DateTime.UtcNow).TotalSeconds;
                    return rem > 0 ? (int)Math.Ceiling(rem) : 0;
                }
                if (_state == ExpiryGuardState.ArmedPaste && _config.PasteFallbackTimeoutSeconds > 0 && _expireAtUtc != DateTime.MaxValue)
                {
                    double rem = (_expireAtUtc - DateTime.UtcNow).TotalSeconds;
                    return rem > 0 ? (int)Math.Ceiling(rem) : 0;
                }
                if (_state == ExpiryGuardState.Paused)
                {
                    double rem = (_pauseUntilUtc - DateTime.UtcNow).TotalSeconds;
                    return rem > 0 ? (int)Math.Ceiling(rem) : 0;
                }
                return 0;
            }
        }

        public ExpiryController(ClipboardMonitor monitor, PasteHook pasteHook, AuditLogger logger, AppConfig config)
        {
            _monitor = monitor;
            _pasteHook = pasteHook;
            _logger = logger;
            _config = config;
            _state = ExpiryGuardState.Idle;
            _activeSummary = "Empty";

            _tickTimer = new System.Windows.Forms.Timer();
            _tickTimer.Interval = 250;
            _tickTimer.Tick += OnTick;
            _tickTimer.Start();

            _pasteGraceTimer = new System.Windows.Forms.Timer();
            _pasteGraceTimer.Tick += OnPasteGraceTick;

            _pasteHook.PasteDetected += OnPasteDetected;
            SyncPasteHook();
        }

        public void UpdateConfig(AppConfig config)
        {
            if (_disposed || config == null)
            {
                return;
            }
            _config = config;
            SyncPasteHook();
            if (_state != ExpiryGuardState.Paused && _state != ExpiryGuardState.Pinned && _state != ExpiryGuardState.Idle)
            {
                _pasteGraceTimer.Stop();
                ArmForCurrentMode();
            }
            RaiseStateChanged();
        }

        public void UpdateActiveSummary(string summary)
        {
            if (_disposed)
            {
                return;
            }
            if (!string.IsNullOrEmpty(summary))
            {
                _activeSummary = summary;
            }
            if (_monitor != null)
            {
                _activeSequence = _monitor.CurrentSequenceNumber;
            }
            RaiseStateChanged();
        }

        public void OnClipboardChanged(ClipboardSnapshot snap)
        {
            if (_disposed || snap == null)
            {
                return;
            }

            _pasteGraceTimer.Stop();
            _activeSequence = snap.SequenceNumber;
            _activeSummary = snap.Summary;
            _pasteCount = 0;

            if (snap.Kind == ClipboardContentKind.Empty)
            {
                if (_state != ExpiryGuardState.Paused)
                {
                    _state = ExpiryGuardState.Idle;
                }
                RaiseStateChanged();
                return;
            }

            if (_state == ExpiryGuardState.Pinned)
            {
                // New copy unpins the previous item
                _state = ExpiryGuardState.Idle;
            }

            if (_state == ExpiryGuardState.Paused)
            {
                RaiseStateChanged();
                return;
            }

            if (_config.ExpiryMode == ClipboardExpiryMode.Disabled)
            {
                _state = ExpiryGuardState.Idle;
                RaiseStateChanged();
                return;
            }

            ArmForCurrentMode();
            _logger.Log("CLIPBOARD_ARMED", string.Format("Mode={0} Content={1} DryRun={2}",
                _config.ExpiryMode, AuditLogger.Quote(_activeSummary), _config.DryRun));
            RaiseStateChanged();
        }

        public void WipeNow()
        {
            if (_disposed)
            {
                return;
            }
            _pasteGraceTimer.Stop();
            ExecuteExpiry("MANUAL_WIPE");
        }

        public void PinCurrent()
        {
            if (_disposed)
            {
                return;
            }
            _pasteGraceTimer.Stop();
            if (_state == ExpiryGuardState.ArmedTimeout || _state == ExpiryGuardState.ArmedPaste)
            {
                _state = ExpiryGuardState.Pinned;
                _logger.Log("CLIPBOARD_PINNED", string.Format("Content={0}", AuditLogger.Quote(_activeSummary)));
                RaiseStateChanged();
            }
        }

        public void PauseForMinutes(int minutes)
        {
            if (_disposed)
            {
                return;
            }
            if (minutes < 1)
            {
                minutes = 1;
            }
            _pasteGraceTimer.Stop();
            _state = ExpiryGuardState.Paused;
            _pauseUntilUtc = DateTime.UtcNow.AddMinutes(minutes);
            _logger.Log("CLIPBOARD_PAUSED", string.Format("Minutes={0}", minutes));
            RaiseStateChanged();
        }

        public void Resume()
        {
            if (_disposed)
            {
                return;
            }
            if (_state == ExpiryGuardState.Paused)
            {
                _state = ExpiryGuardState.Idle;
                _logger.Log("CLIPBOARD_RESUMED", null);
                ClipboardSnapshot snap = _monitor.CaptureSnapshot();
                try
                {
                    _activeSummary = snap.Summary;
                    _activeSequence = snap.SequenceNumber;
                    if (snap.Kind != ClipboardContentKind.Empty && _config.ExpiryMode != ClipboardExpiryMode.Disabled)
                    {
                        ArmForCurrentMode();
                    }
                }
                finally
                {
                    snap.Dispose();
                }
                RaiseStateChanged();
            }
        }

        private void ArmForCurrentMode()
        {
            _pasteCount = 0;
            if (_config.ExpiryMode == ClipboardExpiryMode.TimeoutSeconds)
            {
                _state = ExpiryGuardState.ArmedTimeout;
                _expireAtUtc = DateTime.UtcNow.AddSeconds(_config.TimeoutSeconds);
            }
            else if (_config.ExpiryMode == ClipboardExpiryMode.ExpireAfterPaste)
            {
                _state = ExpiryGuardState.ArmedPaste;
                _expireAtUtc = _config.PasteFallbackTimeoutSeconds > 0
                    ? DateTime.UtcNow.AddSeconds(_config.PasteFallbackTimeoutSeconds)
                    : DateTime.MaxValue;
            }
            else
            {
                _state = ExpiryGuardState.Idle;
            }
        }

        private void SyncPasteHook()
        {
            if (_config.ExpiryMode == ClipboardExpiryMode.ExpireAfterPaste)
            {
                _pasteHook.Start();
            }
            else
            {
                _pasteHook.Stop();
            }
        }

        private void OnPasteDetected()
        {
            if (_disposed || _state != ExpiryGuardState.ArmedPaste)
            {
                return;
            }

            _pasteCount++;
            _logger.Log("PASTE_DETECTED", string.Format("Count={0}/{1} Content={2}",
                _pasteCount, _config.MaxPastesBeforeExpire, AuditLogger.Quote(_activeSummary)));

            if (_pasteCount >= _config.MaxPastesBeforeExpire)
            {
                _pasteGraceTimer.Stop();
                _pasteGraceTimer.Interval = Math.Max(50, _config.PasteGraceDelayMs);
                _pasteGraceTimer.Start();
            }
            else
            {
                RaiseStateChanged();
            }
        }

        private void OnPasteGraceTick(object sender, EventArgs e)
        {
            _pasteGraceTimer.Stop();
            if (!_disposed && _state == ExpiryGuardState.ArmedPaste)
            {
                ExecuteExpiry("EXPIRED_AFTER_PASTE");
            }
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_disposed)
            {
                return;
            }
            if (_state == ExpiryGuardState.Paused)
            {
                if (DateTime.UtcNow >= _pauseUntilUtc)
                {
                    Resume();
                }
                else
                {
                    RaiseStateChanged();
                }
                return;
            }

            if (_state == ExpiryGuardState.ArmedTimeout)
            {
                if (DateTime.UtcNow >= _expireAtUtc)
                {
                    ExecuteExpiry("TIMEOUT_EXPIRED");
                }
                else
                {
                    RaiseStateChanged();
                }
                return;
            }

            if (_state == ExpiryGuardState.ArmedPaste && _expireAtUtc != DateTime.MaxValue)
            {
                if (DateTime.UtcNow >= _expireAtUtc)
                {
                    ExecuteExpiry("PASTE_FALLBACK_TIMEOUT");
                }
                else
                {
                    RaiseStateChanged();
                }
            }
        }

        private void ExecuteExpiry(string reason)
        {
            string prevSummary = _activeSummary;
            bool dry = _config.DryRun;
            bool cleared = true;

            if (!dry)
            {
                cleared = _monitor.ClearClipboard();
            }

            _state = ExpiryGuardState.Idle;
            _activeSummary = dry ? prevSummary : (cleared ? "Empty" : prevSummary);
            if (!dry && cleared && _monitor != null)
            {
                _activeSequence = _monitor.CurrentSequenceNumber;
            }

            _logger.Log(dry ? "CLIPBOARD_WIPE [DRY_RUN]" : "CLIPBOARD_WIPED",
                string.Format("Reason={0} Content={1} Ok={2}", reason, AuditLogger.Quote(prevSummary), cleared));

            RaiseStateChanged();
            Action<string> expHandler = ClipboardExpired;
            if (expHandler != null)
            {
                expHandler(reason);
            }
        }

        private void RaiseStateChanged()
        {
            Action handler = StateChanged;
            if (handler != null)
            {
                handler();
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            _tickTimer.Stop();
            _tickTimer.Dispose();
            _pasteGraceTimer.Stop();
            _pasteGraceTimer.Dispose();
            _pasteHook.PasteDetected -= OnPasteDetected;
        }
    }
}
