using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace XWearBatchExport
{
    /// <summary>Measures the avatar's real world size and view position with baked skinned meshes.</summary>
    public static class CirnoMeasure
    {
        public static void Run()
        {
            try
            {
                var scene = EditorSceneManager.OpenScene(
                    "Assets/Scenes/CirnoAvatar.unity",
                    OpenSceneMode.Single
                );
                var avatar = UnityEngine
                    .Object.FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None)
                    .First()
                    .gameObject;

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                    "Assets/Animations/Cirno_Idle.anim"
                );
                clip.SampleAnimation(avatar, 0f);

                var animator = avatar.GetComponent<Animator>();
                var head = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.Head) : null;
                var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();

                // Render with a known orthographic size and read the silhouette height from pixels;
                // SkinnedMeshRenderer bounds and BakeMesh are unreliable before the animator runs.
                const int size = 512;
                const float orthoHalfHeight = 4f;
                var cameraObject = new GameObject("MeasureCamera");
                var camera = cameraObject.AddComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.orthographic = true;
                camera.orthographicSize = orthoHalfHeight;
                camera.aspect = 1f;
                camera.nearClipPlane = 0.01f;
                camera.farClipPlane = 100f;
                cameraObject.transform.position = new Vector3(0f, orthoHalfHeight, 10f);
                cameraObject.transform.LookAt(new Vector3(0f, orthoHalfHeight, 0f));

                var light = new GameObject("MeasureLight").AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 2f;

                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = Color.white;

                var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32);
                camera.targetTexture = rt;
                camera.Render();

                var previous = RenderTexture.active;
                RenderTexture.active = rt;
                var texture = new Texture2D(size, size, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                texture.Apply();
                RenderTexture.active = previous;

                var pixels = texture.GetPixels32();
                var minRow = int.MaxValue;
                var maxRow = int.MinValue;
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

                var metersPerPixel = orthoHalfHeight * 2f / size;
                var worldMinY = minRow * metersPerPixel;
                var worldMaxY = maxRow * metersPerPixel;
                Debug.Log(
                    $"[Measure] rendered silhouette: rows {minRow}..{maxRow} -> "
                        + $"height={(maxRow - minRow + 1) * metersPerPixel:F3} m "
                        + $"feetY={worldMinY:F3} topY={worldMaxY:F3}"
                );

                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(light.gameObject);
                Debug.Log(
                    $"[Measure] root={avatar.transform.localScale} lossyRoot={avatar.transform.lossyScale} "
                        + $"headWorld={(head == null ? "null" : head.position.ToString())} "
                        + $"viewLocal={descriptor.ViewPosition} "
                        + $"viewWorld={avatar.transform.TransformPoint(descriptor.ViewPosition)}"
                );

                foreach (var t in avatar.GetComponentsInChildren<Transform>(true).Take(3))
                {
                    Debug.Log($"[Measure] {t.name} localScale={t.localScale} lossy={t.lossyScale}");
                }

                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Measure] FAILED: {e}");
                EditorApplication.Exit(1);
            }
        }
    }
}



