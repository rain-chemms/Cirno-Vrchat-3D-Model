using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;

namespace XWearBatchExport
{
    /// <summary>
    /// Final pass: measure the avatar's rendered height, put the view at eye level, tame the
    /// over-bright face materials (VRM emissive maps blow out under VRChat lighting) and rebuild.
    /// </summary>
    public static class CirnoFinalize
    {
        private const string ScenePath = "Assets/Scenes/CirnoAvatar.unity";

        public static void Run()
        {
            RunAsync();
        }

        private static async void RunAsync()
        {
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var avatar = UnityEngine
                    .Object.FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None)
                    .First()
                    .gameObject;

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    "Assets/Animations/Cirno_Idle.anim"
                );
                clip.SampleAnimation(avatar, 0f);

                // Scaling is not perfectly linear on this rig, so converge on the target height.
                const float targetHeight = 0.76f;
                var height = MeasureHeight(avatar);
                for (var i = 0; i < 4 && Mathf.Abs(height - targetHeight) > 0.02f; i++)
                {
                    var factor = targetHeight / height;
                    avatar.transform.localScale = avatar.transform.localScale * factor;
                    clip.SampleAnimation(avatar, 0f);
                    height = MeasureHeight(avatar);
                    Debug.Log($"[Final] rescale pass {i + 1}: scale={avatar.transform.localScale.x:F3} height={height:F3}");
                }

                var animator = avatar.GetComponent<Animator>();
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();

                Debug.Log(
                    $"[Final] renderedHeight={height:F3} m rootScale={avatar.transform.localScale.x:F3} "
                        + $"headWorld={head.position}"
                );

                // Eye height proportional to the avatar, just in front of the face.
                descriptor.ViewPosition = new Vector3(
                    head.position.x,
                    height * 0.88f,
                    head.position.z + height * 0.05f
                );
                Debug.Log($"[Final] ViewPosition={descriptor.ViewPosition}");

                FixFaceMaterials(avatar);

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                AssetDatabase.SaveAssets();

                EditorWindow.GetWindow<VRCSdkControlPanel>();
                if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder))
                {
                    throw new Exception("SDK builder API unavailable");
                }

                builder.SelectAvatar(avatar);
                Debug.Log("[Final] Build & Test started");
                await builder.BuildAndTest(avatar);
                Debug.Log("[Final] Build & Test finished");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Final] FAILED: {e}");
                EditorApplication.Exit(1);
            }
        }

        private static void FixFaceMaterials(GameObject avatar)
        {
            var seen = new HashSet<Material>();
            foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.sharedMaterials)
                {
                    if (material == null || !seen.Add(material))
                    {
                        continue;
                    }

                    var isFace =
                        material.name.IndexOf("Face", StringComparison.OrdinalIgnoreCase) >= 0
                        || material.name.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) >= 0
                        || material.name.IndexOf("Brow", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isFace)
                    {
                        continue;
                    }

                    var emission = material.HasProperty("_EmissionColor")
                        ? material.GetColor("_EmissionColor")
                        : Color.black;
                    var shade = material.HasProperty("_ShadeColor")
                        ? material.GetColor("_ShadeColor")
                        : Color.black;

                    // The wash-out comes from the rim pass and full GI equalisation, not emission
                    // (the emission colour is already black on these materials).
                    if (material.HasProperty("_RimColor"))
                    {
                        material.SetColor("_RimColor", Color.black);
                    }

                    if (material.HasProperty("_GiEqualization"))
                    {
                        material.SetFloat("_GiEqualization", 0.4f);
                    }

                    if (material.HasProperty("_ShadingToonyFactor"))
                    {
                        material.SetFloat("_ShadingToonyFactor", 0.9f);
                    }

                    material.DisableKeyword("_MTOON_RIMMAP");
                    EditorUtility.SetDirty(material);
                    Debug.Log(
                        $"[Final] face material '{material.name}' emission={emission} -> {emission * 0.15f}, "
                            + $"shade={shade}"
                    );
                }
            }
        }

        private static float MeasureHeight(GameObject avatar)
        {
            const int size = 512;
            const float half = 4f;
            var camObj = new GameObject("MeasureCam");
            var cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.orthographic = true;
            cam.orthographicSize = half;
            cam.aspect = 1f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 100f;
            camObj.transform.position = new Vector3(0f, half, 10f);
            camObj.transform.LookAt(new Vector3(0f, half, 0f));

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = Color.white;

            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(size, size, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, size, size), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;

            var pixels = tex.GetPixels32();
            var minRow = int.MaxValue;
            var maxRow = -1;
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var c = pixels[y * size + x];
                    if (c.r + c.g + c.b > 24)
                    {
                        minRow = Mathf.Min(minRow, y);
                        maxRow = Mathf.Max(maxRow, y);
                    }
                }
            }

            var metersPerPixel = half * 2f / size;
            var result = maxRow < 0 ? 0f : (maxRow - Mathf.Max(minRow, 0) + 1) * metersPerPixel;

            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(camObj);
            return result;
        }
    }
}

