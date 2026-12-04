using System;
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
    public static class CirnoShip
    {
        public static void Run() { Go(); }

        private static async void Go()
        {
            try
            {
                var scene = EditorSceneManager.OpenScene("Assets/Scenes/CirnoAvatar.unity", OpenSceneMode.Single);
                var avatar = UnityEngine.Object.FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None).First().gameObject;
                avatar.transform.localScale = new Vector3(1.533f, 1.533f, 1.533f);

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/Cirno_Idle.anim");
                clip.SampleAnimation(avatar, 0f);

                float h = MeasureHeight(avatar);
                var animator = avatar.GetComponent<Animator>();
                var head = animator.GetBoneTransform(HumanBodyBones.Head);
                var d = avatar.GetComponent<VRCAvatarDescriptor>();
                d.ViewPosition = new Vector3(head.position.x, h * 0.88f, head.position.z + h * 0.05f);
                Debug.Log($"[Ship] height={h:F3} headWorld={head.position} ViewPosition={d.ViewPosition} scale={avatar.transform.localScale.x:F3}");

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                AssetDatabase.SaveAssets();

                EditorWindow.GetWindow<VRCSdkControlPanel>();
                if (!VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var b)) throw new Exception("builder unavailable");
                b.SelectAvatar(avatar);
                await b.BuildAndTest(avatar);
                Debug.Log("[Ship] Build & Test finished");
                EditorApplication.Exit(0);
            }
            catch (Exception e) { Debug.LogError($"[Ship] FAILED: {e}"); EditorApplication.Exit(1); }
        }

        private static float MeasureHeight(GameObject avatar)
        {
            const int size = 512; const float half = 4f;
            var o = new GameObject("Cam"); var c = o.AddComponent<Camera>();
            c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = Color.black;
            c.orthographic = true; c.orthographicSize = half; c.aspect = 1f; c.nearClipPlane = 0.01f; c.farClipPlane = 100f;
            o.transform.position = new Vector3(0f, half, 10f); o.transform.LookAt(new Vector3(0f, half, 0f));
            RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = Color.white;
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32); c.targetTexture = rt; c.Render();
            var prev = RenderTexture.active; RenderTexture.active = rt;
            var t = new Texture2D(size, size, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, size, size), 0, 0); t.Apply();
            RenderTexture.active = prev;
            var px = t.GetPixels32(); var maxRow = -1; var minRow = int.MaxValue;
            for (var y = 0; y < size; y++) for (var x = 0; x < size; x++) { var p = px[y * size + x]; if (p.r + p.g + p.b > 24) { maxRow = Mathf.Max(maxRow, y); minRow = Mathf.Min(minRow, y); } }
            var mpp = half * 2f / size;
            var res = maxRow < 0 ? 0f : (maxRow - minRow + 1) * mpp;
            UnityEngine.Object.DestroyImmediate(t); UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(o);
            return res;
        }
    }
}
