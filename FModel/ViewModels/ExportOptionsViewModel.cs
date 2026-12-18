using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Threading;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Writers.UEFormat.Enums;
using FModel.Framework;
using FModel.Settings;

namespace FModel.ViewModels;

public class ExportOptionsViewModel : ViewModel
{
    public bool OverrideOptions
    {
        get;
        set => SetProperty(ref field, value);
    }

    private DispatcherTimer? _feedbackTimer;
    public string? FeedbackMessage
    {
        get;
        private set
        {
            if (!SetProperty(ref field, value)) return;
            RaisePropertyChanged(nameof(HasFeedback));
            RaisePropertyChanged(nameof(ShowInlineFeedback));
            _feedbackTimer?.Stop();
            if (string.IsNullOrWhiteSpace(value)) return;

            if (_feedbackTimer == null)
            {
                _feedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
#pragma warning disable CA2011
                _feedbackTimer.Tick += (_, _) => FeedbackMessage = null;
#pragma warning restore CA2011
            }
            _feedbackTimer.Start();
        }
    }
    public bool HasFeedback => FeedbackMessage != null;
    public bool ShowInlineFeedback => ShowExportImmediatelyOption && HasFeedback;

    public bool IsAutoBatchPresetActive =>
        SelectedMeshFormat == EMeshFormat.ActorX &&
        SelectedMeshQuality == EMeshQuality.Highest &&
        SelectedSocketFormat == ESocketFormat.Bone &&
        SelectedTextureFormat == ETextureFormat.Png &&
        !ExportAllTextureMips &&
        ExportMaterials &&
        ExportMorphTargets &&
        SelectedExportFolderMode == EExportFolderMode.BySkeleton &&
        SaveEmbeddedAnimations &&
        SelectedAnimationExportMode == EAnimationExportMode.ThroughMesh &&
        !FilterAnimMontage &&
        SelectedAnimationRelationshipExportMode == EAnimationRelationshipExportMode.AllCandidatesAndManifest &&
        ExportMeshProfiles &&
        ExportRelationshipManifest &&
        UseSharedAnimationLibrary &&
        IncludeWeakCandidates;

    public bool IsFactoryDefaultsActive =>
        SelectedMeshFormat == EMeshFormat.UEFormat &&
        SelectedMeshQuality == EMeshQuality.Highest &&
        SelectedSocketFormat == ESocketFormat.Bone &&
        SelectedTextureFormat == ETextureFormat.Png &&
        !ExportAllTextureMips &&
        ExportMaterials &&
        ExportMorphTargets &&
        SelectedExportFolderMode == EExportFolderMode.None &&
        !SaveEmbeddedAnimations &&
        SelectedAnimationExportMode == EAnimationExportMode.ThroughMesh &&
        !FilterAnimMontage &&
        SelectedAnimationRelationshipExportMode == EAnimationRelationshipExportMode.ReferencedAndStrongCandidates &&
        !ExportMeshProfiles &&
        ExportRelationshipManifest &&
        UseSharedAnimationLibrary &&
        !IncludeWeakCandidates;

    public bool HasUnsavedChanges
    {
        get
        {
            var settings = UserSettings.Default;
            if (settings == null) return false;

            return !string.Equals(OutputDirectory, settings.ModelDirectory, StringComparison.OrdinalIgnoreCase) ||
                   SelectedMeshFormat != settings.MeshExportFormat ||
                   SelectedNaniteMeshFormat != settings.NaniteMeshExportFormat ||
                   SelectedMeshQuality != settings.MeshQuality ||
                   SelectedSocketFormat != settings.SocketExportFormat ||
                   SelectedCompressionFormat != settings.CompressionFormat ||
                   SelectedMaterialDepth != settings.MaterialExportFormat ||
                   ExportMaterials != settings.SaveEmbeddedMaterials ||
                   (settings.CurrentDir != null && SelectedTexturePlatform != settings.CurrentDir.TexturePlatform) ||
                   SelectedTextureFormat != settings.TextureExportFormat ||
                   ExportHdrTexturesAsHdr != settings.SaveHdrTexturesAsHdr ||
                   ExportMorphTargets != settings.SaveMorphTargets ||
                   TextureQuality != settings.TextureQuality ||
                   ExportAllTextureMips != settings.ExportAllTextureMips ||
                   ExportImmediately != settings.ExportImmediately ||
                   SelectedExportFolderMode != settings.ExportFolderMode ||
                   SaveEmbeddedAnimations != settings.SaveEmbeddedAnimations ||
                   SelectedAnimationExportMode != settings.AnimationExportMode ||
                   FilterAnimMontage != settings.FilterAnimMontage ||
                   SelectedAnimationRelationshipExportMode != settings.AnimationRelationshipExportMode ||
                   ExportMeshProfiles != settings.ExportMeshProfiles ||
                   ExportRelationshipManifest != settings.ExportRelationshipManifest ||
                   UseSharedAnimationLibrary != settings.UseSharedAnimationLibrary ||
                   IncludeWeakCandidates != settings.IncludeWeakCandidates;
        }
    }

    public string PresetStatusLabel
    {
        get
        {
            var baseStatus = IsAutoBatchPresetActive
                ? "AutoBatch Preset Active"
                : IsFactoryDefaultsActive
                    ? "FModel Defaults"
                    : "Custom";

            return ShowExportImmediatelyOption && HasUnsavedChanges
                ? $"{baseStatus} (Unsaved)"
                : baseStatus;
        }
    }

    public string OutputDirectory
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool ShowExportImmediatelyOption { get; }
    public bool ExportImmediately
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IEnumerable<EMeshFormat> MeshFormats { get; } = Enum.GetValues<EMeshFormat>();
    public EMeshFormat SelectedMeshFormat
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            RaisePropertyChanged(nameof(SocketSettingsEnabled));
            RaisePropertyChanged(nameof(CompressionSettingsEnabled));
            RaisePropertyChanged(nameof(TextureFormatsEnabled));

            if (value == EMeshFormat.USD)
            {
                _preUsdTextureFormat = SelectedTextureFormat;
                SelectedTextureFormat = ETextureFormat.Png;
            }
            else if (_preUsdTextureFormat.HasValue)
            {
                SelectedTextureFormat = _preUsdTextureFormat.Value;
                _preUsdTextureFormat = null;
            }
        }
    }

    public IEnumerable<ENaniteMeshFormat> NaniteMeshFormats { get; } = Enum.GetValues<ENaniteMeshFormat>();
    public ENaniteMeshFormat SelectedNaniteMeshFormat
    {
        get;
        set
        {
            if (!SetProperty(ref field, value)) return;
            RaisePropertyChanged(nameof(ShowNaniteWarning));
        }
    }

    public bool ShowNaniteWarning => SelectedNaniteMeshFormat != ENaniteMeshFormat.NoNanite;

    public IEnumerable<EMeshQuality> MeshQualities { get; } = Enum.GetValues<EMeshQuality>();
    public EMeshQuality SelectedMeshQuality
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IEnumerable<ESocketFormat> SocketFormats { get; } = Enum.GetValues<ESocketFormat>();
    public ESocketFormat SelectedSocketFormat
    {
        get;
        set => SetProperty(ref field, value);
    }
    public bool SocketSettingsEnabled => SelectedMeshFormat == EMeshFormat.ActorX;

    public IEnumerable<EFileCompressionFormat> CompressionFormats { get; } = Enum.GetValues<EFileCompressionFormat>();
    public EFileCompressionFormat SelectedCompressionFormat
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool CompressionSettingsEnabled => SelectedMeshFormat == EMeshFormat.UEFormat;

    public IEnumerable<EMaterialDepth> MaterialDepths { get; } = Enum.GetValues<EMaterialDepth>();
    public EMaterialDepth SelectedMaterialDepth
    {
        get;
        set => SetProperty(ref field, value);
    }
    public bool ExportMaterials
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IEnumerable<ETexturePlatform> TexturePlatforms { get; } = Enum.GetValues<ETexturePlatform>();
    public ETexturePlatform SelectedTexturePlatform
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IEnumerable<ETextureFormat> TextureFormats { get; } = Enum.GetValues<ETextureFormat>();
    public ETextureFormat SelectedTextureFormat
    {
        get;
        set => SetProperty(ref field, value);
    }

    private ETextureFormat? _preUsdTextureFormat;
    public bool TextureFormatsEnabled => SelectedMeshFormat != EMeshFormat.USD;

    public bool ExportHdrTexturesAsHdr
    {
        get;
        set => SetProperty(ref field, value);
    }

    public int TextureQuality
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool ExportMorphTargets
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool ExportAllTextureMips
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IEnumerable<EExportFolderMode> ExportFolderModes { get; } = Enum.GetValues<EExportFolderMode>();
    public EExportFolderMode SelectedExportFolderMode
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool SaveEmbeddedAnimations
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IEnumerable<EAnimationExportMode> AnimationExportModes { get; } = Enum.GetValues<EAnimationExportMode>();
    public EAnimationExportMode SelectedAnimationExportMode
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool FilterAnimMontage
    {
        get;
        set => SetProperty(ref field, value);
    }

    public IEnumerable<EAnimationRelationshipExportMode> AnimationRelationshipExportModes { get; } = Enum.GetValues<EAnimationRelationshipExportMode>();
    public EAnimationRelationshipExportMode SelectedAnimationRelationshipExportMode
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool ExportMeshProfiles
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool ExportRelationshipManifest
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool UseSharedAnimationLibrary
    {
        get;
        set => SetProperty(ref field, value);
    }

    public bool IncludeWeakCandidates
    {
        get;
        set => SetProperty(ref field, value);
    }

    public ExportOptionsViewModel(bool showExportImmediatelyOption = false)
    {
        ShowExportImmediatelyOption = showExportImmediatelyOption;
        PropertyChanged += OnOptionPropertyChanged;
        ResetToUserDefaults(silent: true);
    }

    private void OnOptionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IsAutoBatchPresetActive)
            or nameof(IsFactoryDefaultsActive)
            or nameof(HasUnsavedChanges)
            or nameof(PresetStatusLabel)
            or nameof(FeedbackMessage)
            or nameof(HasFeedback)
            or nameof(ShowInlineFeedback)
            or nameof(OverrideOptions))
        {
            return;
        }

        RefreshPresetStatus();
    }

    private void RefreshPresetStatus()
    {
        RaisePropertyChanged(nameof(IsAutoBatchPresetActive));
        RaisePropertyChanged(nameof(IsFactoryDefaultsActive));
        RaisePropertyChanged(nameof(HasUnsavedChanges));
        RaisePropertyChanged(nameof(PresetStatusLabel));
    }

    public void ResetToUserDefaults(bool silent = false, bool resetOverride = true)
    {
        OutputDirectory = UserSettings.Default.ModelDirectory;
        SelectedMeshFormat = UserSettings.Default.MeshExportFormat;
        SelectedNaniteMeshFormat = UserSettings.Default.NaniteMeshExportFormat;
        SelectedMeshQuality = UserSettings.Default.MeshQuality;
        SelectedSocketFormat = UserSettings.Default.SocketExportFormat;
        SelectedCompressionFormat = UserSettings.Default.CompressionFormat;
        SelectedMaterialDepth = UserSettings.Default.MaterialExportFormat;
        ExportMaterials = UserSettings.Default.SaveEmbeddedMaterials;
        SelectedTexturePlatform = UserSettings.Default.CurrentDir.TexturePlatform;
        SelectedTextureFormat = UserSettings.Default.TextureExportFormat;
        ExportHdrTexturesAsHdr = UserSettings.Default.SaveHdrTexturesAsHdr;
        ExportMorphTargets = UserSettings.Default.SaveMorphTargets;
        TextureQuality = UserSettings.Default.TextureQuality;
        ExportAllTextureMips = UserSettings.Default.ExportAllTextureMips;
        ExportImmediately = UserSettings.Default.ExportImmediately;
        SelectedExportFolderMode = UserSettings.Default.ExportFolderMode;
        SaveEmbeddedAnimations = UserSettings.Default.SaveEmbeddedAnimations;
        SelectedAnimationExportMode = UserSettings.Default.AnimationExportMode;
        FilterAnimMontage = UserSettings.Default.FilterAnimMontage;
        SelectedAnimationRelationshipExportMode = UserSettings.Default.AnimationRelationshipExportMode;
        ExportMeshProfiles = UserSettings.Default.ExportMeshProfiles;
        ExportRelationshipManifest = UserSettings.Default.ExportRelationshipManifest;
        UseSharedAnimationLibrary = UserSettings.Default.UseSharedAnimationLibrary;
        IncludeWeakCandidates = UserSettings.Default.IncludeWeakCandidates;

        if (resetOverride)
            OverrideOptions = false;

        RefreshPresetStatus();
        if (!silent)
            FeedbackMessage = "Reverted to saved settings";
    }

    public void SaveAsUserDefaults()
    {
        UserSettings.Default.ModelDirectory = OutputDirectory;
        UserSettings.Default.MeshExportFormat = SelectedMeshFormat;
        UserSettings.Default.NaniteMeshExportFormat = SelectedNaniteMeshFormat;
        UserSettings.Default.MeshQuality = SelectedMeshQuality;
        UserSettings.Default.SocketExportFormat = SelectedSocketFormat;
        UserSettings.Default.CompressionFormat = SelectedCompressionFormat;
        UserSettings.Default.MaterialExportFormat = SelectedMaterialDepth;
        UserSettings.Default.SaveEmbeddedMaterials = ExportMaterials;
        UserSettings.Default.CurrentDir.TexturePlatform = SelectedTexturePlatform;
        UserSettings.Default.TextureExportFormat = SelectedTextureFormat;
        UserSettings.Default.SaveHdrTexturesAsHdr = ExportHdrTexturesAsHdr;
        UserSettings.Default.SaveMorphTargets = ExportMorphTargets;
        UserSettings.Default.TextureQuality = TextureQuality;
        UserSettings.Default.ExportAllTextureMips = ExportAllTextureMips;
        UserSettings.Default.ExportImmediately = ExportImmediately;
        UserSettings.Default.ExportFolderMode = SelectedExportFolderMode;
        UserSettings.Default.SaveEmbeddedAnimations = SaveEmbeddedAnimations;
        UserSettings.Default.AnimationExportMode = SelectedAnimationExportMode;
        UserSettings.Default.FilterAnimMontage = FilterAnimMontage;
        UserSettings.Default.AnimationRelationshipExportMode = SelectedAnimationRelationshipExportMode;
        UserSettings.Default.ExportMeshProfiles = ExportMeshProfiles;
        UserSettings.Default.ExportRelationshipManifest = ExportRelationshipManifest;
        UserSettings.Default.UseSharedAnimationLibrary = UseSharedAnimationLibrary;
        UserSettings.Default.IncludeWeakCandidates = IncludeWeakCandidates;
        UserSettings.Save();

        OverrideOptions = false;
        RefreshPresetStatus();
        FeedbackMessage = "Saved as default";
    }

    public void ApplyAutoBatchPreset()
    {
        SelectedMeshFormat = EMeshFormat.ActorX;
        SelectedMeshQuality = EMeshQuality.Highest;
        SelectedSocketFormat = ESocketFormat.Bone;
        SelectedTextureFormat = ETextureFormat.Png;
        ExportAllTextureMips = false;
        ExportMaterials = true;
        ExportMorphTargets = true;
        SelectedExportFolderMode = EExportFolderMode.BySkeleton;
        SaveEmbeddedAnimations = true;
        SelectedAnimationExportMode = EAnimationExportMode.ThroughMesh;
        FilterAnimMontage = false;
        SelectedAnimationRelationshipExportMode = EAnimationRelationshipExportMode.AllCandidatesAndManifest;
        ExportMeshProfiles = true;
        ExportRelationshipManifest = true;
        UseSharedAnimationLibrary = true;
        IncludeWeakCandidates = true;

        RefreshPresetStatus();
        FeedbackMessage = "Applied AutoBatch preset";
    }

    public void ResetToFactoryDefaults()
    {
        SelectedMeshFormat = EMeshFormat.UEFormat;
        SelectedMeshQuality = EMeshQuality.Highest;
        SelectedSocketFormat = ESocketFormat.Bone;
        SelectedTextureFormat = ETextureFormat.Png;
        ExportAllTextureMips = false;
        ExportMaterials = true;
        ExportMorphTargets = true;
        SelectedExportFolderMode = EExportFolderMode.None;
        SaveEmbeddedAnimations = false;
        SelectedAnimationExportMode = EAnimationExportMode.ThroughMesh;
        FilterAnimMontage = false;
        SelectedAnimationRelationshipExportMode = EAnimationRelationshipExportMode.ReferencedAndStrongCandidates;
        ExportMeshProfiles = false;
        ExportRelationshipManifest = true;
        UseSharedAnimationLibrary = true;
        IncludeWeakCandidates = false;

        RefreshPresetStatus();
        FeedbackMessage = "Restored FModel defaults";
    }

    public ExportOptions BuildOptions() => new(
        SelectedMeshFormat,
        SelectedNaniteMeshFormat,
        SelectedMeshQuality,
        SelectedTexturePlatform,
        SelectedTextureFormat,
        TextureQuality,
        ExportHdrTexturesAsHdr,
        ExportAllTextureMips,
        SelectedMaterialDepth,
        ExportMaterials,
        ExportMorphTargets,
        SelectedSocketFormat,
        SelectedCompressionFormat,
        SelectedExportFolderMode,
        SaveEmbeddedAnimations,
        SelectedAnimationExportMode,
        FilterAnimMontage,
        SelectedAnimationRelationshipExportMode,
        ExportMeshProfiles,
        ExportRelationshipManifest,
        UseSharedAnimationLibrary,
        IncludeWeakCandidates
    );
}
