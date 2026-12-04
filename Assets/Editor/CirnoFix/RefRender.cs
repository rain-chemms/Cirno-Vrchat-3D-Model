using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace XWearBatchExport
{
    public static class RefRender
    {
        public static void Run()
        {
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/CirnoAvatar.unity", OpenSceneMode.Single);
            var avatar = UnityEngine.Object.FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None).First().gameObject;
            Debug.Log($"[Ref] rootScale={avatar.transform.localScale}");
            avatar.transform.localScale = new Vector3(1.533f, 1.533f, 1.533f);

            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/Cirno_Idle.anim");
            clip.SampleAnimation(avatar, 0f);

            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.position = new Vector3(1.2f, 0.5f, 0f);
            cube.transform.localScale = Vector3.one;

            var camObj = new GameObject("RefCam");
            var cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.1f, 0.1f, 0.12f);
            cam.orthographic = true;
            cam.orthographicSize = 1.5f;
            cam.aspect = 1f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 50f;
            camObj.transform.position = new Vector3(0.2f, 1.5f, 6f);
            camObj.transform.LookAt(new Vector3(0.2f, 1.5f, 0f));

            var light = new GameObject("RefLight").AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.5f;
            light.transform.rotation = Quaternion.Euler(30, 150, 0);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.35f, 0.35f, 0.4f);

            var rt = new RenderTexture(800, 800, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(800, 800, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, 800, 800), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            System.IO.File.WriteAllBytes("Export/Cirno_ref.png", tex.EncodeToPNG());
            Debug.Log("[Ref] rendered with 1m reference cube");

            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(camObj);
            UnityEngine.Object.DestroyImmediate(light.gameObject);
            UnityEngine.Object.DestroyImmediate(cube);
            EditorApplication.Exit(0);
        }
    }
}
