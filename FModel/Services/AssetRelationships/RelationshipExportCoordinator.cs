using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using CUE4Parse.FileProvider;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Exporters;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Relationships;
using FModel.Framework;
using FModel.Views.Resources.Controls;
using Serilog;
using CUE4ParseObject = CUE4Parse.UE4.Assets.Exports.UObject;

namespace FModel.Services.AssetRelationships;

public sealed class RelationshipExportCoordinator
{
    public static RelationshipExportCoordinator Instance { get; } = new();

    private static readonly ILogger Log = Serilog.Log.ForContext<RelationshipExportCoordinator>();
    private readonly object _gate = new();
    private AssetRelationshipIndex? _index;
    private IFileProvider? _provider;
    private readonly Dictionary<string, IReadOnlyList<MeshAnimationRelationship>> _relationshipsByMesh = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _queuedAnimationTargets = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _failedAnimationLoads = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AnimationExportAuditRecord> _auditRecords = [];
    private bool _warnedIncompleteGraph;

    private RelationshipExportCoordinator()
    {
    }

    public void Reset()
    {
        lock (_gate)
        {
            _index = null;
            _provider = null;
            _relationshipsByMesh.Clear();
            _queuedAnimationTargets.Clear();
            _failedAnimationLoads.Clear();
            _auditRecords.Clear();
            _warnedIncompleteGraph = false;
        }
    }

    public IReadOnlyList<AnimationExportAuditRecord> GetAuditRecordsSnapshot()
    {
        lock (_gate)
        {
            return _auditRecords.ToArray();
        }
    }

    public void QueueRelatedAnimations(
        USkinnedAsset mesh,
        IFileProvider provider,
        ExportSession session,
        ExportOptions options)
    {
        if (!ShouldUseRelationshipExport(options)) return;

        AssetRelationshipIndex index;
        lock (_gate)
        {
            if (!ReferenceEquals(_provider, provider))
            {
                _provider = provider;
                _index = null;
                _relationshipsByMesh.Clear();
                _queuedAnimationTargets.Clear();
                _failedAnimationLoads.Clear();
                _auditRecords.Clear();
                _warnedIncompleteGraph = false;
            }

            _index ??= new AssetRelationshipIndexer(provider).Build(CancellationToken.None, options.ExportMeshProfiles);
            index = _index;
        }

        var meshPath = AssetPathNormalizer.NormalizeObjectPath(mesh.GetPathName(), provider);
        if (!index.SkeletalMeshByPath.TryGetValue(meshPath, out var meshProfile))
        {
            Log.Warning("Relationship index did not contain mesh {MeshPath}; manifest will use skeleton fallback only", meshPath);
            return;
        }

        var resolver = new MeshAnimationRelationshipResolver();
        var relationships = resolver.Resolve(meshProfile, index.Animations, index.ReferenceGraph);

        lock (_gate)
        {
            _relationshipsByMesh[meshPath] = relationships;
        }

        if (!relationships.Any(x => x.RelationshipLevel is MeshAnimationRelationshipLevel.DirectReference or MeshAnimationRelationshipLevel.StrongCandidate) &&
            !_warnedIncompleteGraph)
        {
            _warnedIncompleteGraph = true;
            FLogger.Append(ELog.Warning, () => FLogger.Text("Animation relationship graph has no direct/strong evidence for at least one exported mesh; Skeleton-only candidates are preserved in manifests. Use All Candidates or Legacy if needed.", Constants.WHITE, true));
        }

        foreach (var relationship in relationships)
        {
            index.AnimationByPath.TryGetValue(relationship.AnimationAssetPath, out var animationMetadata);
            var (shouldExport, decision, reason) = RelationshipExportPolicy.Evaluate(relationship, animationMetadata, options);

            if (decision == AnimationExportDecisionKind.SkippedIncompatibleSkeleton)
            {
                continue;
            }

            if (!shouldExport)
            {
                if (decision == AnimationExportDecisionKind.FilteredAnimMontage)
                {
                    Log.Debug("[Relationship Export] Filtered AnimMontage '{AnimationPath}'", relationship.AnimationAssetPath);
                }
                else if (decision == AnimationExportDecisionKind.SkippedBrokenAdditive)
                {
                    Log.Debug("[Relationship Export] Skipped broken additive animation '{AnimationPath}': {Reason}", relationship.AnimationAssetPath, reason);
                }

                RecordAudit(meshPath, relationship, animationMetadata, decision, reason, null, null);
                continue;
            }

            var outputFolder = GroupedExportHelper.GetRelationshipAnimationOutputFolder(
                animationMetadata!.SkeletonPath,
                mesh.Name,
                options);
            var outputFileName = GroupedExportHelper.GetRelationshipAnimationOutputFileName(
                animationMetadata.AssetName,
                animationMetadata.AssetPath,
                options);
            var cacheKey = RelationshipExportPolicy.BuildQueueCacheKey(
                animationMetadata.AssetPath,
                outputFolder,
                outputFileName);

            bool alreadyQueued;
            bool previousLoadFailed;
            lock (_gate)
            {
                alreadyQueued = _queuedAnimationTargets.Contains(cacheKey);
                previousLoadFailed = !alreadyQueued && _failedAnimationLoads.Contains(animationMetadata.AssetPath);
            }

            if (alreadyQueued)
            {
                RecordAudit(
                    meshPath,
                    relationship,
                    animationMetadata,
                    AnimationExportDecisionKind.DeduplicatedAlreadyQueued,
                    "already_queued_in_session",
                    outputFolder,
                    outputFileName);
                continue;
            }

            if (previousLoadFailed)
            {
                RecordAudit(
                    meshPath,
                    relationship,
                    animationMetadata,
                    AnimationExportDecisionKind.SkippedLoadFailed,
                    "previous_load_failed_in_session",
                    outputFolder,
                    outputFileName);
                continue;
            }

            if (!provider.TryLoadPackageObject(animationMetadata.AssetPath, out CUE4ParseObject export) ||
                export is not UAnimationAsset animation)
            {
                lock (_gate)
                {
                    _failedAnimationLoads.Add(animationMetadata.AssetPath);
                }

                RecordAudit(
                    meshPath,
                    relationship,
                    animationMetadata,
                    AnimationExportDecisionKind.SkippedLoadFailed,
                    "try_load_package_object_failed",
                    outputFolder,
                    outputFileName);
                continue;
            }

            if (options.FilterAnimMontage && animation is UAnimMontage)
            {
                Log.Debug("[Relationship Export] Filtered runtime AnimMontage '{AnimationPath}'", animationMetadata.AssetPath);
                RecordAudit(
                    meshPath,
                    relationship,
                    animationMetadata,
                    AnimationExportDecisionKind.FilteredAnimMontage,
                    "filter_anim_montage=true; runtime_type=UAnimMontage",
                    outputFolder,
                    outputFileName);
                continue;
            }

            if (animation is UAnimSequence runtimeSequence &&
                runtimeSequence.AdditiveAnimType != EAdditiveAnimationType.AAT_None &&
                !runtimeSequence.IsValidAdditive())
            {
                Log.Debug("[Relationship Export] Skipped runtime broken additive '{AnimationPath}'", animationMetadata.AssetPath);
                RecordAudit(
                    meshPath,
                    relationship,
                    animationMetadata,
                    AnimationExportDecisionKind.SkippedBrokenAdditive,
                    $"broken_additive=true; runtime_additive_type={runtimeSequence.AdditiveAnimType}; ref_pose_type={runtimeSequence.RefPoseType}",
                    outputFolder,
                    outputFileName);
                continue;
            }

            bool addedToSessionCache;
            lock (_gate)
            {
                addedToSessionCache = _queuedAnimationTargets.Add(cacheKey);
            }

            if (!addedToSessionCache)
            {
                RecordAudit(
                    meshPath,
                    relationship,
                    animationMetadata,
                    AnimationExportDecisionKind.DeduplicatedAlreadyQueued,
                    "already_queued_in_session",
                    outputFolder,
                    outputFileName);
                continue;
            }

            session.Add(new AnimationExporter(animation)
            {
                OutputFolderOverride = outputFolder,
                OutputFileNameOverride = outputFileName
            });

            RecordAudit(
                meshPath,
                relationship,
                animationMetadata,
                AnimationExportDecisionKind.Export,
                "queued",
                outputFolder,
                outputFileName);
        }
    }

    public void WriteManifests(string exportDirectory, ExportOptions options, IReadOnlyList<ExportResult>? results)
    {
        if (results == null || !options.ExportRelationshipManifest && !options.ExportMeshProfiles) return;

        AssetRelationshipIndex? index;
        IFileProvider? provider;
        IReadOnlyDictionary<string, IReadOnlyList<MeshAnimationRelationship>> relationshipsByMesh;
        IReadOnlyList<AnimationExportAuditRecord> auditRecords;
        lock (_gate)
        {
            index = _index;
            provider = _provider;
            relationshipsByMesh = new Dictionary<string, IReadOnlyList<MeshAnimationRelationship>>(_relationshipsByMesh, StringComparer.OrdinalIgnoreCase);
            auditRecords = _auditRecords.ToArray();
        }

        if (index == null || relationshipsByMesh.Count == 0) return;

        try
        {
            RelationshipManifestWriter.Write(exportDirectory, options, index, relationshipsByMesh, results, provider, auditRecords);
            FLogger.Append(ELog.Information, () => FLogger.Text("Wrote animation relationship manifests and indexes.", Constants.WHITE, true));
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to write relationship manifests");
            FLogger.Append(ex);
        }
    }

    private void RecordAudit(
        string meshPath,
        MeshAnimationRelationship relationship,
        AnimationMetadata? animationMetadata,
        AnimationExportDecisionKind decision,
        string reason,
        string? outputFolder,
        string? outputFileName)
    {
        var record = new AnimationExportAuditRecord
        {
            MeshAssetPath = meshPath,
            AnimationAssetPath = relationship.AnimationAssetPath,
            AnimationName = animationMetadata?.AssetName ?? AssetReferenceGraph.GetAssetName(relationship.AnimationAssetPath),
            AnimationType = animationMetadata?.AssetType ?? string.Empty,
            SkeletonPath = animationMetadata?.SkeletonPath,
            RelationshipLevel = relationship.RelationshipLevel,
            CompatibilityStatus = relationship.CompatibilityStatus,
            Decision = decision,
            Reason = reason,
            OutputFolder = outputFolder,
            OutputFileName = outputFileName
        };

        lock (_gate)
        {
            _auditRecords.Add(record);
        }
    }

    private static bool ShouldUseRelationshipExport(ExportOptions options)
    {
        return options.ExportAnimations &&
               options.AnimationRelationshipExportMode != EAnimationRelationshipExportMode.LegacySkeletonExport;
    }
}
