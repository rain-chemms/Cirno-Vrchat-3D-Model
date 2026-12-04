using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using XWear.IO.Runtime;
using XWear.IO.Runtime.Components.AccessoryRoot;
using XWear.IO.Runtime.Components.Meshes;
using XWear.IO.Runtime.Container;
using XWear.IO.Runtime.Materials;
using XWear.IO.Runtime.Materials.Shader;

namespace XWearBatchExport
{
    /// <summary>
    /// Re-opens an exported .xwear with the package's own reader, prints what the archive
    /// contains and renders a preview of the archived mesh.
    /// </summary>
    public static class XWearVerifyAndPreview
    {
        public static void Run()
        {
            try
            {
                var args = Environment.GetCommandLineArgs();
                var xwearPath = Path.GetFullPath(GetArg(args, "-xwearIn"));
                var previewPath = Path.GetFullPath(GetArg(args, "-previewOut"));
                var cameraDirection = ParseDirection(
                    args,
                    "-camDir",
                    new Vector3(0.45f, 0.25f, 1f)
                );

                // Start from an empty scene before loading the archive: switching scenes later
                // would unload the meshes that were just built from the .xwear file.
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                using var fs = File.OpenRead(xwearPath);
                using var opener = new XResourceOpener(fs);

                var item = opener.OpenXItem();
                Debug.Log(
                    $"[XWearVerify] XItemVersion={item.XItemVersion} "
                        + $"resources={item.XResourceInfoList.Count} "
                        + $"materials={item.XResourceMaterials.Count} "
                        + $"textures={item.XResourceTextures.Count}"
                );

                foreach (var info in item.XResourceInfoList)
                {
                    var license = info.License?.contents?.FirstOrDefault();
                    Debug.Log(
                        $"[XWearVerify] info type={info.Type} guid={info.Guid} "
                            + $"itemName='{license?.itemName}' author='{license?.author}'"
                    );
                }

                var dressInfo = item.XResourceInfoList.First(x => x.Type == XResourceInfo.XResourceType.Dress);
                var resource = opener.OpenXResource(dressInfo.Guid);
                Debug.Log(
                    $"[XWearVerify] resource '{resource.Name}' components={resource.Components.Count} "
                        + $"humanoidMap={(resource.XResourceHumanoidMap == null ? "null" : "present")}"
                );

                foreach (var component in resource.Components)
                {
                    Debug.Log($"[XWearVerify]   component {component.GetType().Name}");
                }

                var accessoryRoot = resource.Components.OfType<XResourceAccessoryRoot>().FirstOrDefault();
                if (accessoryRoot != null)
                {
                    Debug.Log(
                        $"[XWearVerify] accessoryRoot useDefaultParent={accessoryRoot.UseDefaultParent} "
                            + $"defaultParent={(accessoryRoot.DefaultParent.HasValue ? accessoryRoot.DefaultParent.Value.ToString() : "null")} "
                            + $"fittingOriginGuid='{accessoryRoot.FittingOriginGuid}'"
                    );
                }

                var meshFilter = resource.Components.OfType<XResourceMeshFilter>().FirstOrDefault();
                var skinnedRenderer = resource.Components
                    .OfType<XResourceSkinnedMeshRenderer>()
                    .FirstOrDefault();
                var mesh = meshFilter != null
                    ? opener.OpenMesh(meshFilter).Mesh
                    : opener.OpenMesh(skinnedRenderer).Mesh;

                if (skinnedRenderer != null)
                {
                    Debug.Log(
                        $"[XWearVerify] skinned mesh bones={skinnedRenderer.Bones.Length} "
                            + $"rootBoneGuid='{skinnedRenderer.RootBoneGuid}' "
                            + $"boneGuids=[{string.Join(", ", skinnedRenderer.Bones.Select(x => x.BoneGuid))}]"
                    );
                }
                var vertices = mesh.vertices;
                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                foreach (var vertex in vertices)
                {
                    min = Vector3.Min(min, vertex);
                    max = Vector3.Max(max, vertex);
                }

                mesh.RecalculateBounds();

                if (mesh.boneWeights != null && mesh.boneWeights.Length == mesh.vertexCount)
                {
                    var weights = mesh.boneWeights;
                    var perBone = new float[32];
                    var unweighted = 0;
                    foreach (var weight in weights)
                    {
                        perBone[weight.boneIndex0] += weight.weight0;
                        perBone[weight.boneIndex1] += weight.weight1;
                        perBone[weight.boneIndex2] += weight.weight2;
                        perBone[weight.boneIndex3] += weight.weight3;
                        if (weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3 < 0.001f)
                        {
                            unweighted++;
                        }
                    }

                    var summary = string.Join(
                        ", ",
                        perBone.Select((value, index) => (value, index))
                            .Where(x => x.value > 0.01f)
                            .Select(x => $"bone{x.index}:{x.value:F1}")
                    );
                    Debug.Log(
                        $"[XWearVerify] boneWeights per bone [{summary}] "
                            + $"unweightedVertices={unweighted} bindposes={mesh.bindposes.Length}"
                    );
                }
                Debug.Log(
                    $"[XWearVerify] mesh '{mesh.name}' verts={mesh.vertexCount} "
                        + $"tris={mesh.triangles.Length / 3} subMeshes={mesh.subMeshCount} "
                        + $"uv={mesh.uv.Length} normals={mesh.normals.Length}"
                );
                Debug.Log(
                    $"[XWearVerify] vertexRange min={Fmt(min)} max={Fmt(max)} size={Fmt(max - min)} "
                        + $"boundsCenter={Fmt(mesh.bounds.center)} boundsExtents={Fmt(mesh.bounds.extents)}"
                );

                var material = item.XResourceMaterials.First();
                Debug.Log($"[XWearVerify] material '{material.Name}' shader='{material.ShaderName}'");
                var baseColor = TryGetColor(material, "_BaseColor", out var color);
                if (!baseColor)
                {
                    baseColor = TryGetColor(material, "_Color", out color);
                }

                if (baseColor)
                {
                    Debug.Log($"[XWearVerify] baseColor={color}");
                }

                foreach (var property in material.ShaderProperties)
                {
                    if (property is ShaderColorProperty colorProperty
                        && (colorProperty.PropertyName == "_ShadeColor"
                            || colorProperty.PropertyName == "_Color"
                            || colorProperty.PropertyName == "_BaseColor"))
                    {
                        Debug.Log(
                            $"[XWearVerify] colorProperty {colorProperty.PropertyName}={colorProperty.Color}"
                        );
                    }
                }

                var t = resource.RootGameObject.Transform;
                Debug.Log(
                    $"[XWearVerify] transform position={t.Position} rotation={t.Rotation.eulerAngles} "
                        + $"localScale={t.LocalScale}"
                );

                // Build a throwaway preview object from the archived data only.
                var go = new GameObject(resource.Name);
                go.transform.position = t.Position;
                go.transform.rotation = t.Rotation;
                go.transform.localScale = t.LocalScale;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;

                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = BuildPreviewMaterial(material, baseColor ? color : Color.white);

                var localRadius = (max - min).magnitude * 0.5f;
                var worldRadius = Mathf.Max(localRadius * go.transform.lossyScale.magnitude, 0.02f);

                // A freshly created renderer reports empty bounds until it has been
                // registered with the render system, so render on the next editor update.
                EditorApplication.delayCall += () =>
                {
                    try
                    {
                        Debug.Log(
                            $"[XWearVerify] localRadius={localRadius:F6} worldRadius={worldRadius:F6} "
                                + $"rendererBoundsCenter={Fmt(renderer.bounds.center)} "
                                + $"rendererBoundsExtents={Fmt(renderer.bounds.extents)} "
                                + $"isVisible={renderer.isVisible}"
                        );

                        var radius = Mathf.Max(renderer.bounds.extents.magnitude, 0.02f);
                        RenderPreview(go, renderer, radius, previewPath, cameraDirection);
                        Debug.Log($"[XWearVerify] preview written to {previewPath}");
                        EditorApplication.Exit(0);
                    }
                    catch (Exception e)
                    {
                        Debug.LogError($"[XWearVerify] render FAILED: {e}");
                        EditorApplication.Exit(1);
                    }
                };
                EditorApplication.QueuePlayerLoopUpdate();
            }
            catch (Exception e)
            {
                Debug.LogError($"[XWearVerify] FAILED: {e}");
                EditorApplication.Exit(1);
            }
        }

        private static Vector3 ParseDirection(string[] args, string name, Vector3 fallback)
        {
            var raw = GetArg(args, name);
            if (string.IsNullOrEmpty(raw))
            {
                return fallback;
            }

            var parts = raw.Split(',');
            if (parts.Length != 3)
            {
                return fallback;
            }

            return new Vector3(
                float.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture),
                float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture),
                float.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture)
            );
        }

        private static string GetArg(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            if (index >= 0 && index + 1 < args.Length)
            {
                return args[index + 1];
            }

            throw new ArgumentException($"missing argument {name}");
        }

        private static bool TryGetColor(XResourceMaterial material, string propertyName, out Color color)
        {
            foreach (var property in material.ShaderProperties)
            {
                if (property is ShaderColorProperty colorProperty
                    && string.Equals(colorProperty.PropertyName, propertyName, StringComparison.Ordinal))
                {
                    color = colorProperty.Color;
                    return true;
                }
            }

            color = default;
            return false;
        }

        private static Material BuildPreviewMaterial(XResourceMaterial source, Color color)
        {
            var shader = Shader.Find(source.ShaderName);

            // The archive stores the canonical UniVRM name; this project renders with URP,
            // so preview with the URP variant when one is available.
            if (
                GraphicsSettings.currentRenderPipeline != null
                && source.ShaderName == "VRM10/MToon10"
            )
            {
                var urpMToon = Shader.Find("VRM10/Universal Render Pipeline/MToon10");
                if (urpMToon != null)
                {
                    shader = urpMToon;
                }
            }

            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }

            var material = new Material(shader) { name = source.Name };

            // Mirror every scalar/colour the archive stored so transparency, culling and the
            // toon parameters of the preview match what VRoid will see.
            foreach (var property in source.ShaderProperties)
            {
                switch (property)
                {
                    case ShaderFloatProperty floatProperty
                        when material.HasProperty(floatProperty.PropertyName):
                        material.SetFloat(floatProperty.PropertyName, floatProperty.Value);
                        break;
                    case ShaderColorProperty colorProperty
                        when material.HasProperty(colorProperty.PropertyName):
                        material.SetColor(colorProperty.PropertyName, colorProperty.Color);
                        break;
                }
            }

            material.renderQueue = source.RenderQueue;

            // MToon keeps some render state in material properties only the editor sets up; force
            // blending here so a translucent item really renders translucent in the preview.
            if (color.a < 0.99f)
            {
                material.SetOverrideTag("RenderType", "Transparent");
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.SetFloat("_M_SrcBlend", 5f);
                material.SetFloat("_M_DstBlend", 10f);
                material.SetFloat("_M_ZWrite", 0f);
                material.renderQueue = 3000;
            }

            if (material.HasProperty("_BaseColor"))
            {
                material.SetColor("_BaseColor", color);
            }

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", color);
            }

            if (material.HasProperty("_Smoothness"))
            {
                material.SetFloat("_Smoothness", 0.35f);
            }

            return material;
        }

        private static string Fmt(Vector3 value)
        {
            return $"({value.x:F6}, {value.y:F6}, {value.z:F6})";
        }

        private static void RenderPreview(GameObject target, Renderer renderer, float radius, string path, Vector3 cameraDirection)
        {
            var center = renderer.bounds.center;
            if (radius <= 0f)
            {
                radius = 0.05f;
            }

            var cameraObject = new GameObject("PreviewCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.09f, 0.10f, 0.12f, 1f);
            camera.fieldOfView = 35f;
            camera.nearClipPlane = Mathf.Max(radius * 0.01f, 0.0005f);
            camera.farClipPlane = radius * 100f;
            camera.allowHDR = false;
            camera.allowMSAA = true;

            var direction = cameraDirection.normalized;
            var distance = radius / Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.15f;
            cameraObject.transform.position = center + direction * distance;
            cameraObject.transform.LookAt(center);

            var key = new GameObject("KeyLight").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.6f;
            key.transform.rotation = Quaternion.Euler(35f, -40f, 0f);

            var fill = new GameObject("FillLight").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.color = new Color(0.75f, 0.8f, 1f);
            fill.transform.rotation = Quaternion.Euler(10f, 150f, 0f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.22f, 0.23f, 0.28f);

            Debug.Log(
                $"[XWearVerify] camera pos={Fmt(cameraObject.transform.position)} "
                    + $"target={Fmt(center)} radius={radius:F6} distance={distance:F6} "
                    + $"isVisible={renderer.isVisible}"
            );

            const int width = 1200;
            const int height = 900;

            var renderTexture = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = renderTexture;
            camera.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = renderTexture;
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;

            var pixels = texture.GetPixels32();
            var background = new Color32(23, 26, 31, 255);
            var nonBackground = pixels.Count(x => Mathf.Abs(x.r - background.r) > 6
                || Mathf.Abs(x.g - background.g) > 6
                || Mathf.Abs(x.b - background.b) > 6);
            Debug.Log($"[XWearVerify] rendered pixels changed from background: {nonBackground}/{pixels.Length}");

            File.WriteAllBytes(path, texture.EncodeToPNG());

            camera.targetTexture = null;
            renderTexture.Release();
            UnityEngine.Object.DestroyImmediate(texture);
            UnityEngine.Object.DestroyImmediate(renderTexture);
            UnityEngine.Object.DestroyImmediate(target);
            UnityEngine.Object.DestroyImmediate(cameraObject);
            UnityEngine.Object.DestroyImmediate(key.gameObject);
            UnityEngine.Object.DestroyImmediate(fill.gameObject);
        }
    }
}



