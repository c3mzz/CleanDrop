using System;
using System.IO;
using System.Runtime.Serialization;

namespace CleanDrop.Config
{
    public enum ClipboardExpiryMode
    {
        TimeoutSeconds = 0,
        ExpireAfterPaste = 1,
        Disabled = 2
    }

    public enum ClipboardImageGuardMode
    {
        WarnAndAsk = 0,
        AutoSanitize = 1,
        Off = 2
    }

    public enum SanitizePreset
    {
        MetadataOnly = 0,
        Stealth = 1
    }

    [DataContract]
    public class AppConfig
    {
        [DataMember]
        public bool DryRun { get; set; }

        [DataMember]
        public ClipboardExpiryMode ExpiryMode { get; set; }

        [DataMember]
        public int TimeoutSeconds { get; set; }

        [DataMember]
        public int PasteGraceDelayMs { get; set; }

        [DataMember]
        public int PasteFallbackTimeoutSeconds { get; set; }

        [DataMember]
        public int MaxPastesBeforeExpire { get; set; }

        [DataMember]
        public ClipboardImageGuardMode ImageGuardMode { get; set; }

        [DataMember]
        public SanitizePreset DefaultDropPreset { get; set; }

        [DataMember]
        public bool ShowDiffAfterClean { get; set; }

        [DataMember]
        public bool DropZoneAlwaysOnTop { get; set; }

        [DataMember]
        public bool DarkMode { get; set; }

        [DataMember]
        public string OutputSubfolderName { get; set; }

        [DataMember]
        public bool ReplaceInPlaceMetadata { get; set; }

        [DataMember]
        public bool ReplaceInPlaceStealth { get; set; }

        [DataMember]
        public bool ForceReencodeMetadata { get; set; }

        [DataMember]
        public bool ContextMenuReplaceInPlace { get; set; }

        // Stealth transform settings
        [DataMember]
        public bool EnableSubtleNoise { get; set; }

        [DataMember]
        public int NoiseStrength { get; set; }

        [DataMember]
        public bool EnableColorShift { get; set; }

        [DataMember]
        public double HueShiftMaxDegrees { get; set; }

        [DataMember]
        public double SaturationShiftPercent { get; set; }

        [DataMember]
        public double BrightnessShiftPercent { get; set; }

        [DataMember]
        public bool EnableBorderCrop { get; set; }

        [DataMember]
        public int BorderCropPixels { get; set; }

        [DataMember]
        public bool EnableMicroRotate { get; set; }

        [DataMember]
        public double MicroRotateMaxDegrees { get; set; }

        [DataMember]
        public bool EnableResizeAdjust { get; set; }

        [DataMember]
        public int ResizePercent { get; set; }

        [DataMember]
        public int MaxDimensionPx { get; set; }

        [DataMember]
        public int JpegQuality { get; set; }

        // Watermark detection toggles
        [DataMember]
        public bool DetectProvenanceMetadata { get; set; }

        [DataMember]
        public bool DetectLsbAnomalies { get; set; }

        [DataMember]
        public bool DetectTiledOverlay { get; set; }

        [DataMember]
        public bool DetectCornerOverlay { get; set; }

        public AppConfig()
        {
            DryRun = false;
            ExpiryMode = ClipboardExpiryMode.TimeoutSeconds;
            TimeoutSeconds = 30;
            PasteGraceDelayMs = 250;
            PasteFallbackTimeoutSeconds = 120;
            MaxPastesBeforeExpire = 1;
            ImageGuardMode = ClipboardImageGuardMode.WarnAndAsk;
            DefaultDropPreset = SanitizePreset.MetadataOnly;
            ShowDiffAfterClean = false;
            DropZoneAlwaysOnTop = true;
            DarkMode = true;
            OutputSubfolderName = "cleaned";
            ReplaceInPlaceMetadata = true;
            ReplaceInPlaceStealth = false;
            ForceReencodeMetadata = true;
            ContextMenuReplaceInPlace = true;

            EnableSubtleNoise = true;
            NoiseStrength = 2;
            EnableColorShift = true;
            HueShiftMaxDegrees = 1.0;
            SaturationShiftPercent = 1.5;
            BrightnessShiftPercent = 0.8;
            EnableBorderCrop = true;
            BorderCropPixels = 2;
            EnableMicroRotate = true;
            MicroRotateMaxDegrees = 0.45;
            EnableResizeAdjust = false;
            ResizePercent = 99;
            MaxDimensionPx = 0;
            JpegQuality = 90;

            DetectProvenanceMetadata = true;
            DetectLsbAnomalies = true;
            DetectTiledOverlay = true;
            DetectCornerOverlay = true;
        }

        [OnDeserializing]
        private void OnDeserializing(StreamingContext context)
        {
            DryRun = false;
            ExpiryMode = ClipboardExpiryMode.TimeoutSeconds;
            TimeoutSeconds = 30;
            PasteGraceDelayMs = 250;
            PasteFallbackTimeoutSeconds = 120;
            MaxPastesBeforeExpire = 1;
            ImageGuardMode = ClipboardImageGuardMode.WarnAndAsk;
            DefaultDropPreset = SanitizePreset.MetadataOnly;
            ShowDiffAfterClean = false;
            DropZoneAlwaysOnTop = true;
            DarkMode = true;
            OutputSubfolderName = "cleaned";
            ReplaceInPlaceMetadata = true;
            ReplaceInPlaceStealth = false;
            ForceReencodeMetadata = true;
            ContextMenuReplaceInPlace = true;

            EnableSubtleNoise = true;
            NoiseStrength = 2;
            EnableColorShift = true;
            HueShiftMaxDegrees = 1.0;
            SaturationShiftPercent = 1.5;
            BrightnessShiftPercent = 0.8;
            EnableBorderCrop = true;
            BorderCropPixels = 2;
            EnableMicroRotate = true;
            MicroRotateMaxDegrees = 0.45;
            EnableResizeAdjust = false;
            ResizePercent = 99;
            MaxDimensionPx = 0;
            JpegQuality = 90;

            DetectProvenanceMetadata = true;
            DetectLsbAnomalies = true;
            DetectTiledOverlay = true;
            DetectCornerOverlay = true;
        }

        public AppConfig Clone()
        {
            AppConfig copy = (AppConfig)MemberwiseClone();
            copy.Validate();
            return copy;
        }

        public void Validate()
        {
            if (TimeoutSeconds < 1) TimeoutSeconds = 1;
            if (TimeoutSeconds > 86400) TimeoutSeconds = 86400;

            if (PasteGraceDelayMs < 50) PasteGraceDelayMs = 50;
            if (PasteGraceDelayMs > 5000) PasteGraceDelayMs = 5000;

            if (PasteFallbackTimeoutSeconds < 0) PasteFallbackTimeoutSeconds = 0;
            if (PasteFallbackTimeoutSeconds > 86400) PasteFallbackTimeoutSeconds = 86400;

            if (MaxPastesBeforeExpire < 1) MaxPastesBeforeExpire = 1;
            if (MaxPastesBeforeExpire > 20) MaxPastesBeforeExpire = 20;

            if (NoiseStrength < 0) NoiseStrength = 0;
            if (NoiseStrength > 8) NoiseStrength = 8;

            if (HueShiftMaxDegrees < 0.0) HueShiftMaxDegrees = 0.0;
            if (HueShiftMaxDegrees > 5.0) HueShiftMaxDegrees = 5.0;

            if (SaturationShiftPercent < 0.0) SaturationShiftPercent = 0.0;
            if (SaturationShiftPercent > 10.0) SaturationShiftPercent = 10.0;

            if (BrightnessShiftPercent < 0.0) BrightnessShiftPercent = 0.0;
            if (BrightnessShiftPercent > 5.0) BrightnessShiftPercent = 5.0;

            if (BorderCropPixels < 0) BorderCropPixels = 0;
            if (BorderCropPixels > 10) BorderCropPixels = 10;

            if (MicroRotateMaxDegrees < 0.05) MicroRotateMaxDegrees = 0.05;
            if (MicroRotateMaxDegrees > 0.95) MicroRotateMaxDegrees = 0.95;

            if (ResizePercent < 50) ResizePercent = 50;
            if (ResizePercent > 100) ResizePercent = 100;

            if (MaxDimensionPx < 0) MaxDimensionPx = 0;
            if (MaxDimensionPx > 16384) MaxDimensionPx = 16384;

            if (JpegQuality < 70) JpegQuality = 70;
            if (JpegQuality > 100) JpegQuality = 100;

            string sub = OutputSubfolderName == null ? "cleaned" : OutputSubfolderName.Trim();
            char[] invalid = Path.GetInvalidFileNameChars();
            for (int i = 0; i < invalid.Length; i++)
            {
                sub = sub.Replace(invalid[i].ToString(), string.Empty);
            }
            sub = sub.Replace(".", string.Empty).Trim();
            if (string.IsNullOrEmpty(sub))
            {
                sub = "cleaned";
            }
            OutputSubfolderName = sub;
        }
    }
}
