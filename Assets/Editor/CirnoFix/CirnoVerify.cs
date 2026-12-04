using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UniVRM10;
using VRC.SDK3.Avatars.Components;

namespace XWearBatchExport
{
    /// <summary>Read-only check of the built avatar plus a built-in pipeline render.</summary>
    public static class CirnoVerify
    {
        private const string ScenePath = "Assets/Scenes/CirnoAvatar.unity";
        private const string PreviewPath = "Export/Cirno_Avatar_preview.png";

        public static void Run()
        {
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var avatar = UnityEngine
                    .Object.FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None)
                    .First()
                    .gameObject;

                Debug.Log(
                    $"[Verify] pipeline={(GraphicsSettings.defaultRenderPipeline == null ? "Built-in" : GraphicsSettings.defaultRenderPipeline.name)} "
                        + $"rootScale={avatar.transform.localScale} lossy={avatar.transform.lossyScale}"
                );

                var shaders = avatar
                    .GetComponentsInChildren<Renderer>(true)
                    .SelectMany(r => r.sharedMaterials)
                    .Where(m => m != null)
                    .Select(m => m.shader.name)
                    .Distinct()
                    .ToArray();
                Debug.Log($"[Verify] shaders=[{string.Join(", ", shaders)}]");

                var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
                Debug.Log(
                    $"[Verify] viewPos={descriptor.ViewPosition} eyeLook={descriptor.enableEyeLook} "
                        + $"leftEye={(descriptor.customEyeLookSettings.leftEye == null ? "null" : descriptor.customEyeLookSettings.leftEye.name)} "
                        + $"rightEye={(descriptor.customEyeLookSettings.rightEye == null ? "null" : descriptor.customEyeLookSettings.rightEye.name)}"
                );

                var vrm = avatar.GetComponent<Vrm10Instance>();
                Debug.Log(
                    $"[Verify] Vrm10Instance={(vrm == null ? "null" : "ok")} "
                        + $"headBone={(vrm != null && vrm.TryGetBoneTransform(HumanBodyBones.Head, out var h) ? h.name : "unresolved")}"
                );

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    "Assets/Animations/Cirno_Idle.anim"
                );
                clip.SampleAnimation(avatar, 0f);

                Render(avatar);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Verify] FAILED: {e}");
                EditorApplication.Exit(1);
            }
        }

        private static void Render(GameObject avatar)
        {
            var headY = 1.5f;
            var animator = avatar.GetComponent<Animator>();
            var head = animator != null && animator.isHuman
                ? animator.GetBoneTransform(HumanBodyBones.Head)
                : null;
            if (head != null)
            {
                headY = head.position.y;
            }

            var height = headY * 1.16f;
            var center = new Vector3(0f, height * 0.5f, 0f);

            const int width = 900;
            const int heightPx = 1200;
            var cameraObject = new GameObject("VerifyCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.11f, 0.13f, 1f);
            camera.orthographic = true;
            camera.orthographicSize = height * 1.25f;
            camera.aspect = (float)width / heightPx;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 50f;
            cameraObject.transform.position = center + new Vector3(0f, 0f, Mathf.Max(height * 2f, 2f));
            cameraObject.transform.LookAt(center);

            var key = new GameObject("KeyLight").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.4f;
            key.transform.rotation = Quaternion.Euler(25f, 160f, 0f);

            var fill = new GameObject("FillLight").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.6f;
            fill.color = new Color(0.8f, 0.85f, 1f);
            fill.transform.rotation = Quaternion.Euler(10f, 20f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.32f, 0.33f, 0.38f);

            var rt = new RenderTexture(width, heightPx, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = rt;
            camera.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var texture = new Texture2D(width, heightPx, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, width, heightPx), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;

            Directory.CreateDirectory(Path.GetDirectoryName(PreviewPath));
            File.WriteAllBytes(PreviewPath, texture.EncodeToPNG());
            Debug.Log($"[Verify] preview written, height≈{height:F2} m");

            camera.targetTexture = null;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(cameraObject);
            UnityEngine.Object.DestroyImmediate(key.gameObject);
            UnityEngine.Object.DestroyImmediate(fill.gameObject);
        }
    }
}


