using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDKBase;

namespace XWearBatchExport
{
    /// <summary>
    /// Configures VRChat face tracking on the Cirno avatar so the mouth moves:
    /// audio-driven visemes (LipSync = Viseme Blend Shape Face Tracking) plus hardware
    /// jaw/mouth tracking (JawOpen / MouthOpen), all routed through one Blendshapes Set.
    /// </summary>
    public static class CirnoFaceTracking
    {
        private const string ScenePath = "Assets/Scenes/CirnoAvatar.unity";

        // Face mesh blendshape names in this VRM. "VRC.v_E " really has a trailing space.
        private const string ShapeA = "VRC.v_aa";

        public static void Run()
        {
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var descriptor = UnityEngine.Object
                    .FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None)
                    .FirstOrDefault();
                if (descriptor == null)
                {
                    throw new Exception("no VRCAvatarDescriptor in scene");
                }

                var face = FindFaceMesh(descriptor);
                if (face == null)
                {
                    throw new Exception($"no SkinnedMeshRenderer with a '{ShapeA}' blendshape");
                }

                DumpBlendshapes(face);

                descriptor.enableFaceTracking = true;
                descriptor.useAllTrackingKeys = true;
                descriptor.faceTrackingMeshes = new List<SkinnedMeshRenderer> { face };
                descriptor.faceTrackingBlendshapesSetList = new List<VRCAvatarDescriptor.FaceTrackingBlendshapesSet>
                {
                    BuildSet(face),
                };
                // Route audio-driven visemes through the Face Tracking system as well, so the
                // mouth also moves for anyone simply talking (no tracking hardware needed).
                descriptor.lipSync = VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShapeFaceTracking;
                descriptor.MouthOpenBlendShapeName = ShapeA;
                descriptor.visemeDampenMode = VRCAvatarDescriptor.VisemeDampenMode.None;
                descriptor.visemeDampenAmount = 0f;

                EditorUtility.SetDirty(descriptor);
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, ScenePath);
                AssetDatabase.SaveAssets();

                Verify(descriptor, face);
                Debug.Log("[FaceTracking] scene saved: " + ScenePath);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[FaceTracking] FAILED: " + e);
                EditorApplication.Exit(1);
            }
        }

        private static SkinnedMeshRenderer FindFaceMesh(VRCAvatarDescriptor descriptor)
        {
            foreach (var smr in descriptor.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh;
                if (mesh == null)
                {
                    continue;
                }

                for (var i = 0; i < mesh.blendShapeCount; i++)
                {
                    if (string.Equals(mesh.GetBlendShapeName(i), ShapeA, StringComparison.Ordinal))
                    {
                        return smr;
                    }
                }
            }

            return null;
        }

        private static void DumpBlendshapes(SkinnedMeshRenderer face)
        {
            var mesh = face.sharedMesh;
            Debug.Log(
                $"[FaceTracking] face mesh '{face.name}' -> '{mesh.name}' shapes={mesh.blendShapeCount} path={Path(face.transform)}"
            );
            for (var i = 0; i < mesh.blendShapeCount; i++)
            {
                Debug.Log($"[FaceTracking]   [{i}] '{mesh.GetBlendShapeName(i)}'");
            }
        }

        private static string Path(Transform t)
        {
            var parts = new List<string>();
            for (var c = t; c != null; c = c.parent)
            {
                parts.Insert(0, c.name);
            }

            return string.Join("/", parts);
        }

        private static VRCAvatarDescriptor.FaceTrackingBlendshapesSet BuildSet(SkinnedMeshRenderer face)
        {
            var keyCount = (int)VRCAvatarDescriptor.FaceTrackingKey.Max;
            var visemeCount = (int)VRC_AvatarDescriptor.Viseme.Count;
            var set = new VRCAvatarDescriptor.FaceTrackingBlendshapesSet
            {
                setName = "Default",
                setWeight = 1f,
                faceTrackingBlendshapeNames = new string[keyCount],
                faceTrackingBlendshapeMultipliers = Enumerable.Repeat(1f, keyCount).ToArray(),
                visemeBlendshapeNames = new string[visemeCount],
                visemeBlendshapeMultipliers = Enumerable.Repeat(1f, visemeCount).ToArray(),
            };

            void Map(VRCAvatarDescriptor.FaceTrackingKey key, string shape)
            {
                set.faceTrackingBlendshapeNames[(int)key] = shape;
            }

            void MapViseme(VRC_AvatarDescriptor.Viseme viseme, string shape)
            {
                set.visemeBlendshapeNames[(int)viseme] = shape;
            }

            // Audio-driven visemes: the VRM already ships the VRChat viseme shapes.
            MapViseme(VRC_AvatarDescriptor.Viseme.sil, "VRC.v_sil");
            MapViseme(VRC_AvatarDescriptor.Viseme.PP, "VRC.v_PP");
            MapViseme(VRC_AvatarDescriptor.Viseme.FF, "VRC.v_FF");
            MapViseme(VRC_AvatarDescriptor.Viseme.TH, "VRC.v_TH");
            MapViseme(VRC_AvatarDescriptor.Viseme.DD, "VRC.v_DD");
            MapViseme(VRC_AvatarDescriptor.Viseme.kk, "VRC.v_kk");
            MapViseme(VRC_AvatarDescriptor.Viseme.CH, "VRC.v_CH");
            MapViseme(VRC_AvatarDescriptor.Viseme.SS, "VRC.v_SS");
            MapViseme(VRC_AvatarDescriptor.Viseme.nn, "VRC.v_nn");
            MapViseme(VRC_AvatarDescriptor.Viseme.RR, "VRC.v_RR");
            MapViseme(VRC_AvatarDescriptor.Viseme.aa, ShapeA);
            MapViseme(VRC_AvatarDescriptor.Viseme.E, "VRC.v_E "); // trailing space is in the mesh
            MapViseme(VRC_AvatarDescriptor.Viseme.ih, "VRC.v_ih");
            MapViseme(VRC_AvatarDescriptor.Viseme.oh, "VRC.v_oh");
            MapViseme(VRC_AvatarDescriptor.Viseme.ou, "VRC.v_ou");

            // Hardware tracking: the model has no jaw bone, so jaw opening drives the open shape.
            Map(VRCAvatarDescriptor.FaceTrackingKey.JawOpen, ShapeA);
            Map(VRCAvatarDescriptor.FaceTrackingKey.MouthClosed, "VRC.v_sil");

            var mapped = set.faceTrackingBlendshapeNames.Count(n => !string.IsNullOrEmpty(n));
            Debug.Log(
                $"[FaceTracking] set '{set.setName}' visemes={set.visemeBlendshapeNames.Count(n => !string.IsNullOrEmpty(n))} trackingKeys={mapped} keyCount={keyCount} visemeCount={visemeCount}"
            );
            return set;
        }

        private static void Verify(VRCAvatarDescriptor descriptor, SkinnedMeshRenderer face)
        {
            Debug.Log(
                $"[FaceTracking] verify: enableFaceTracking={descriptor.enableFaceTracking} "
                    + $"useAllTrackingKeys={descriptor.useAllTrackingKeys} "
                    + $"lipSync={descriptor.lipSync} "
                    + $"meshes={(descriptor.faceTrackingMeshes == null ? "null" : descriptor.faceTrackingMeshes.Count.ToString())} "
                    + $"sets={(descriptor.faceTrackingBlendshapesSetList == null ? "null" : descriptor.faceTrackingBlendshapesSetList.Count.ToString())}"
            );

            if (descriptor.faceTrackingMeshes == null || descriptor.faceTrackingMeshes.Count != 1)
            {
                throw new Exception("faceTrackingMeshes not applied");
            }

            if (descriptor.faceTrackingMeshes[0] != face)
            {
                throw new Exception("face tracking mesh is not the face renderer");
            }

            var set = descriptor.faceTrackingBlendshapesSetList[0];
            Debug.Log(
                $"[FaceTracking] verify set: name='{set.setName}' weight={set.setWeight} "
                    + $"JawOpen='{set.faceTrackingBlendshapeNames[(int)VRCAvatarDescriptor.FaceTrackingKey.JawOpen]}' "
                    + $"MouthClosed='{set.faceTrackingBlendshapeNames[(int)VRCAvatarDescriptor.FaceTrackingKey.MouthClosed]}' "
                    + $"viseme_aa='{set.visemeBlendshapeNames[(int)VRC_AvatarDescriptor.Viseme.aa]}'"
            );

            // Every mapped blendshape name must exist on the mesh, otherwise VRChat skips it.
            var mesh = face.sharedMesh;
            var missing = new List<string>();
            foreach (var name in set.visemeBlendshapeNames.Concat(set.faceTrackingBlendshapeNames))
            {
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var found = false;
                for (var i = 0; i < mesh.blendShapeCount; i++)
                {
                    if (string.Equals(mesh.GetBlendShapeName(i), name, StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    missing.Add(name);
                }
            }

            Debug.Log($"[FaceTracking] verify missing-on-mesh={(missing.Count == 0 ? "none" : string.Join(", ", missing))}");
            if (missing.Count > 0)
            {
                throw new Exception("mappings reference blendshapes missing on the mesh: " + string.Join(", ", missing));
            }
        }
    }
}
