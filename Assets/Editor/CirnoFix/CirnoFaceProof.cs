using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Avatars.Components;

namespace XWearBatchExport
{
    /// <summary>
    /// Renders the head with each candidate mouth blendshape fully applied, using baked meshes
    /// (batchmode does not refresh skinned blendshapes for Camera.Render). Writes
    /// Export/mouth-<shape>.png so the best "open mouth" shape can be picked by eye.
    /// </summary>
    public static class CirnoFaceProof
    {
        private const string ScenePath = "Assets/Scenes/CirnoAvatar.unity";

        private static readonly string[] Candidates =
        {
            "VRC.v_aa", "VRC.v_oh", "VRC.v_ou", "VRC.v_E ", "VRC.v_ih",
            "Fcl_MTH_O", "Fcl_MTH_Large", "Fcl_ALL_Joy",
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

                var bounds = face.bounds;
                var focus = bounds.center;
                var height = bounds.size.y * 0.95f;
                Debug.Log($"[FaceProof] face bounds center={focus} size={bounds.size} rootScale={avatar.transform.lossyScale}");

                var key = NewLight(new Color(1f, 0.97f, 0.93f), 1.5f, Quaternion.Euler(15f, 165f, 0f));
                var fill = NewLight(new Color(0.82f, 0.87f, 1f), 0.65f, Quaternion.Euler(5f, 25f, 0f));
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.34f, 0.35f, 0.4f);

                var neutral = Spawn(face, Bake(face), "ProofNeutral");
                Render(focus, height, "Export/mouth-neutral.png");

                foreach (var name in Candidates)
                {
                    var index = IndexOf(face.sharedMesh, name);
                    if (index < 0)
                    {
                        Debug.Log($"[FaceProof] MISSING {name}");
                        continue;
                    }

                    face.SetBlendShapeWeight(index, 100f);
                    var posed = Spawn(face, Bake(face), "Proof" + name.Trim());
                    face.SetBlendShapeWeight(index, 0f);

                    neutral.SetActive(false);
                    Render(focus, height, $"Export/mouth-{Safe(name)}.png");
                    neutral.SetActive(true);
                    UnityEngine.Object.DestroyImmediate(posed);
                    Debug.Log($"[FaceProof] rendered {name}");
                }

                UnityEngine.Object.DestroyImmediate(neutral);
                UnityEngine.Object.DestroyImmediate(key.gameObject);
                UnityEngine.Object.DestroyImmediate(fill.gameObject);
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[FaceProof] FAILED: " + e);
                EditorApplication.Exit(1);
            }
        }

        private static string Safe(string name)
        {
            return name.Trim().Replace(' ', '_').Replace('.', '_');
        }

        private static Mesh Bake(SkinnedMeshRenderer smr)
        {
            var mesh = new Mesh();
            smr.BakeMesh(mesh, true);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static GameObject Spawn(SkinnedMeshRenderer source, Mesh mesh, string name)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            go.transform.localScale = source.transform.lossyScale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = source.sharedMaterials;
            return go;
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

        private static Light NewLight(Color color, float intensity, Quaternion rotation)
        {
            var light = new GameObject("ProofLight").AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.transform.rotation = rotation;
            return light;
        }

        private static void Render(Vector3 focus, float height, string path)
        {
            const int width = 640;
            const int heightPx = 640;
            var camObj = new GameObject("ProofCam");
            var cam = camObj.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.11f, 0.12f, 0.14f, 1f);
            cam.orthographic = true;
            cam.orthographicSize = height * 0.5f;
            cam.aspect = 1f;
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 10f;
            camObj.transform.position = focus + new Vector3(0f, 0f, 1.5f);
            camObj.transform.LookAt(focus);

            var rt = new RenderTexture(width, heightPx, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            cam.Render();
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, heightPx, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, heightPx), 0, 0);
            tex.Apply();
            RenderTexture.active = previous;

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, tex.EncodeToPNG());

            cam.targetTexture = null;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(tex);
            UnityEngine.Object.DestroyImmediate(rt);
            UnityEngine.Object.DestroyImmediate(camObj);
        }
    }
}
