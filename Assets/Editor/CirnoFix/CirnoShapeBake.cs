using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace XWearBatchExport
{
    /// <summary>
    /// Measures how much each candidate blendshape actually deforms the face mesh, using
    /// SkinnedMeshRenderer.BakeMesh (renderer output cannot be trusted in batchmode).
    /// Prints moved vertex count, max delta and the world-space bbox of the change.
    /// </summary>
    public static class CirnoShapeBake
    {
        private const string ScenePath = "Assets/Scenes/CirnoAvatar.unity";

        private static readonly string[] Candidates =
        {
            "VRC.v_aa", "VRC.v_oh", "VRC.v_E ", "VRC.v_ih", "VRC.v_ou", "VRC.v_sil",
            "Fcl_MTH_A", "Fcl_MTH_I", "Fcl_MTH_U", "Fcl_MTH_E", "Fcl_MTH_O",
            "Fcl_MTH_Large", "Fcl_MTH_Close", "Fcl_ALL_Joy", "Fcl_ALL_Angry",
        };

        public static void Run()
        {
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var avatar = UnityEngine.Object
                    .FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None)
                    .First()
                    .gameObject;
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/Cirno_Idle.anim");
                if (clip != null)
                {
                    clip.SampleAnimation(avatar, 0f);
                }

                var face = avatar
                    .GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .First(s => s.sharedMesh != null && IndexOf(s.sharedMesh, "VRC.v_aa") >= 0);
                face.updateWhenOffscreen = true;

                var neutral = Bake(face);
                Debug.Log($"[ShapeBake] mesh='{face.sharedMesh.name}' verts={neutral.Length} bounds={face.bounds.center}/{face.bounds.size}");

                var report = new List<string>();
                foreach (var name in Candidates)
                {
                    var index = IndexOf(face.sharedMesh, name);
                    if (index < 0)
                    {
                        report.Add($"{name,-16} MISSING");
                        continue;
                    }

                    face.SetBlendShapeWeight(index, 100f);
                    var posed = Bake(face);
                    face.SetBlendShapeWeight(index, 0f);

                    var moved = 0;
                    var maxDelta = 0f;
                    var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    for (var v = 0; v < neutral.Length; v++)
                    {
                        var d = (posed[v] - neutral[v]).magnitude;
                        if (d <= 1e-5f)
                        {
                            continue;
                        }

                        moved++;
                        maxDelta = Mathf.Max(maxDelta, d);
                        min = Vector3.Min(min, neutral[v]);
                        max = Vector3.Max(max, neutral[v]);
                    }

                    report.Add(
                        $"{name,-16} idx={index,2} moved={moved,5}/{neutral.Length} maxDelta={maxDelta:F4} "
                            + (moved > 0 ? $"bbox=({min.x:F3},{min.y:F3},{min.z:F3})-({max.x:F3},{max.y:F3},{max.z:F3})" : "")
                    );
                }

                foreach (var line in report)
                {
                    Debug.Log("[ShapeBake] " + line);
                }

                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[ShapeBake] FAILED: " + e);
                EditorApplication.Exit(1);
            }
        }

        private static Vector3[] Bake(SkinnedMeshRenderer smr)
        {
            var mesh = new Mesh();
            smr.BakeMesh(mesh, true);
            var verts = mesh.vertices;
            UnityEngine.Object.DestroyImmediate(mesh);
            return verts;
        }

        private static int IndexOf(Mesh mesh, string shape)
        {
            for (var i = 0; i < mesh.blendShapeCount; i++)
            {
                if (string.Equals(mesh.GetBlendShapeName(i), shape, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }
    }
}
