#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CUE4Parse.FileProvider;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Exporters;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Relationships;
using Newtonsoft.Json;

namespace FModel.Services.AssetRelationships;

public static class RelationshipManifestWriter
{
    public static void Write(
        string exportDirectory,
        ExportOptions options,
        AssetRelationshipIndex index,
        IReadOnlyDictionary<string, IReadOnlyList<MeshAnimationRelationship>> relationshipsByMesh,
        IReadOnlyList<ExportResult> results,
        IFileProvider? provider = null,
        IReadOnlyList<AnimationExportAuditRecord>? auditRecords = null)
    {
        Directory.CreateDirectory(exportDirectory);
        var manifestsDirectory = Path.Combine(exportDirectory, "Manifests");
        var indexDirectory = Path.Combine(exportDirectory, "Index");
        Directory.CreateDirectory(manifestsDirectory);
        Directory.CreateDirectory(indexDirectory);

        var exportedFiles = RelationshipManifestBuilder.BuildExportedFileMap(exportDirectory, results, provider);

        if (options.ExportMeshProfiles || options.ExportRelationshipManifest)
        {
            WriteJson(Path.Combine(indexDirectory, "assets.json"), new
            {
                schema_version = "1.0",
                skeletal_meshes = index.SkeletalMeshes.Select(ToJsonMeshProfile).ToArray(),
                animations = index.Animations.Select(ToJsonAnimationMetadata).ToArray()
            });
        }

        if (options.ExportRelationshipManifest)
        {
            WriteJson(Path.Combine(indexDirectory, "references.json"), new
            {
                schema_version = "1.0",
                edges = index.ReferenceGraph.Edges.Select(edge => new
                {
                    source_asset = edge.SourceAsset,
                    target_asset = edge.TargetAsset,
                    reference_type = edge.ReferenceType.ToString(),
                    evidence_source = edge.EvidenceSource,
                    property_path = edge.PropertyPath,
                    is_soft_reference = edge.IsSoftReference
                }).ToArray()
            });

            WriteJson(Path.Combine(indexDirectory, "export_index.json"), new
            {
                schema_version = "1.0",
                exports = exportedFiles.Select(kvp => new
                {
                    asset_path = kvp.Key,
                    files = kvp.Value
                }).ToArray(),
                skipped_animations = RelationshipManifestBuilder.BuildSkippedAnimationRecords(auditRecords)
            });

            foreach (var (meshPath, relationships) in relationshipsByMesh)
            {
                if (!index.SkeletalMeshByPath.TryGetValue(meshPath, out var mesh)) continue;
                var manifestName = GroupedExportHelper.SanitizeFolderName(mesh.AssetName);
                if (string.IsNullOrEmpty(manifestName)) manifestName = "Mesh";
                var manifestPath = Path.Combine(manifestsDirectory, $"{manifestName}.{GroupedExportHelper.GetShortHash(mesh.AssetPath)}.animmap.json");
                WriteJson(manifestPath, RelationshipManifestBuilder.BuildMeshManifest(mesh, relationships, index, exportedFiles));
            }
        }
    }

    private static object ToJsonMeshProfile(SkeletalMeshProfile mesh) => new
    {
        asset_path = mesh.AssetPath,
        asset_name = mesh.AssetName,
        asset_type = mesh.AssetType,
        skeleton_path = mesh.SkeletonPath,
        skeleton_group = string.IsNullOrWhiteSpace(mesh.SkeletonPath)
            ? null
            : GroupedExportHelper.GetSkeletonFolderNameFromPath(mesh.SkeletonPath),
        mesh_role = mesh.MeshRole,
        mesh_role_inferred = mesh.MeshRoleInferred,
        bone_count = mesh.BoneCount,
        lod_count = mesh.LodCount,
        references = mesh.References,
        source_package = mesh.SourcePackage,
        extraction_status = mesh.ExtractionStatus,
        reference_skeleton = mesh.ReferenceSkeleton.Select(bone => new { name = bone.Name, parent_index = bone.ParentIndex }).ToArray(),
        weighted_bone_profile = mesh.WeightedBoneProfile == null ? null : new
        {
            profile_status = mesh.WeightedBoneProfile.ProfileStatus,
            unavailable_reason = mesh.WeightedBoneProfile.UnavailableReason,
            skeleton_bones = mesh.WeightedBoneProfile.SkeletonBones,
            effective_bones = mesh.WeightedBoneProfile.EffectiveBones
        }
    };

    private static object ToJsonAnimationMetadata(AnimationMetadata animation) => new
    {
        asset_path = animation.AssetPath,
        asset_name = animation.AssetName,
        asset_type = animation.AssetType,
        skeleton_path = animation.SkeletonPath,
        skeleton_group = string.IsNullOrWhiteSpace(animation.SkeletonPath)
            ? null
            : GroupedExportHelper.GetSkeletonFolderNameFromPath(animation.SkeletonPath),
        duration = animation.Duration,
        frame_count = animation.FrameCount,
        retarget_source = animation.RetargetSource,
        retarget_source_asset = animation.RetargetSourceAsset,
        references = animation.References,
        referenced_by = animation.ReferencedBy,
        track_bone_names = animation.TrackBoneNames,
        is_additive = animation.IsAdditive,
        additive_anim_type = animation.AdditiveAnimType,
        ref_pose_type = animation.RefPoseType,
        ref_pose_seq = animation.RefPoseSeq,
        ref_frame_index = animation.RefFrameIndex,
        is_valid_additive = animation.IsValidAdditive,
        is_broken_additive = animation.IsBrokenAdditive,
        game_strip_additive_ref_pose = animation.GameStripAdditiveRefPose,
        contains_additive_segment = animation.ContainsAdditiveSegment,
        contains_broken_additive_segment = animation.ContainsBrokenAdditiveSegment,
        is_aim_offset_sample = animation.IsAimOffsetSample,
        extraction_status = animation.ExtractionStatus
    };

    private static void WriteJson(string path, object value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonConvert.SerializeObject(value, Formatting.Indented), Encoding.UTF8);
    }
}
