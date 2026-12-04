using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using XWear.IO.Editor;
using XWear.IO.Runtime.Components.AccessoryRoot;
using XWear.IO.Runtime.Exporter;
using XWear.IO.Runtime.Licensing;
using XWear.XWearPackage.Editor.Exporter;
using XWear.XWearPackage.Editor.Window;

namespace XWearBatchExport
{
    /// <summary>
    /// Batch-mode entry point that runs the official XWear exporter on the "Bow" accessory
    /// in SampleScene and writes a .xwear file.
    /// </summary>
    public static class XWearBatchExporter
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        public static void Export()
        {
            try
            {
                var cmdArgs = Environment.GetCommandLineArgs();
                var outPath = Path.GetFullPath(
                    GetArg(cmdArgs, "-xwearOut")
                        ?? Path.Combine(Directory.GetCurrentDirectory(), "Export", "Bow.xwear")
                );
                var itemName = GetArg(cmdArgs, "-xwearName") ?? "Bow";

                var outDir = Path.GetDirectoryName(outPath);
                if (!string.IsNullOrEmpty(outDir))
                {
                    Directory.CreateDirectory(outDir);
                }

                if (!File.Exists(ScenePath))
                {
                    throw new FileNotFoundException("Scene not found", ScenePath);
                }

                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                Debug.Log($"[XWearBatch] opened scene '{scene.path}' roots={scene.rootCount}");

                var root = FindExportRoot(scene);
                if (root == null)
                {
                    throw new Exception("No accessory root GameObject found in the scene");
                }

                Debug.Log($"[XWearBatch] export root = '{root.name}'");
                LogHierarchy(root.transform, 0);

                var accessoryRoot = root.GetComponent<AccessoryRootComponent>();
                if (accessoryRoot == null)
                {
                    Debug.LogWarning("[XWearBatch] root has no AccessoryRootComponent, adding one");
                    accessoryRoot = root.AddComponent<AccessoryRootComponent>();
                    accessoryRoot.useDefaultParent = false;
                }

                // Optional override of the accessory's default attach bone. The exporter works on a
                // duplicate of this object, so the value is restored afterwards and the scene is
                // never saved.
                var previousUseDefaultParent = accessoryRoot.useDefaultParent;
                var previousDefaultParent = accessoryRoot.defaultParent;

                var useDefaultParentArg = GetArg(cmdArgs, "-useDefaultParent");
                var parentBoneArg = GetArg(cmdArgs, "-parentBone");
                if (!string.IsNullOrEmpty(useDefaultParentArg))
                {
                    accessoryRoot.useDefaultParent = bool.Parse(useDefaultParentArg);
                }

                if (!string.IsNullOrEmpty(parentBoneArg))
                {
                    accessoryRoot.defaultParent = (HumanBodyBones)Enum.Parse(
                        typeof(HumanBodyBones),
                        parentBoneArg,
                        ignoreCase: true
                    );
                }

                Debug.Log(
                    $"[XWearBatch] AccessoryRoot useDefaultParent={accessoryRoot.useDefaultParent} "
                        + $"defaultParent={accessoryRoot.defaultParent} "
                        + $"fittingOrigin={(accessoryRoot.fittingOriginTransform == null ? "null" : accessoryRoot.fittingOriginTransform.name)}"
                );

                // Optional MToon conversion.
                // The project renders with URP, so the scene keeps a URP MToon material, while the
                // archive records the canonical "VRM10/MToon10" shader name that VRoid/UniVRM know.
                var useMtoon = string.Equals(
                    GetArg(cmdArgs, "-mtoon"),
                    "true",
                    StringComparison.OrdinalIgnoreCase
                );
                var saveScene = string.Equals(
                    GetArg(cmdArgs, "-saveScene"),
                    "true",
                    StringComparison.OrdinalIgnoreCase
                );

                var meshRenderer = root.GetComponent<MeshRenderer>();
                Material originalMaterial = null;
                Material displayMaterial = null;
                Material exportMaterial = null;

                if (useMtoon)
                {
                    if (meshRenderer == null)
                    {
                        throw new Exception("MToon conversion needs a MeshRenderer on the export root");
                    }

                    originalMaterial = meshRenderer.sharedMaterial;
                    var baseColor = new Color(1f, 1f, 1f, 1f);
                    if (originalMaterial != null)
                    {
                        if (originalMaterial.HasProperty("_BaseColor"))
                        {
                            baseColor = originalMaterial.GetColor("_BaseColor");
                        }
                        else if (originalMaterial.HasProperty("_Color"))
                        {
                            baseColor = originalMaterial.GetColor("_Color");
                        }
                    }

                    displayMaterial = CreateMToonMaterial(
                        baseColor,
                        "VRM10/Universal Render Pipeline/MToon10",
                        "M_Ribbon_MToon",
                        "Assets/Materials/M_Ribbon_MToon.mat"
                    );
                    meshRenderer.sharedMaterial = displayMaterial;
                    Debug.Log($"[XWearBatch] scene material -> '{displayMaterial.shader.name}'");

                    if (saveScene)
                    {
                        EditorSceneManager.MarkSceneDirty(scene);
                        EditorSceneManager.SaveScene(scene);
                        Debug.Log($"[XWearBatch] scene saved: {scene.path}");
                    }

                    exportMaterial = CreateMToonMaterial(
                        baseColor,
                        "VRM10/MToon10",
                        "M_Ribbon_MToon",
                        null
                    );
                    meshRenderer.sharedMaterial = exportMaterial;
                    Debug.Log(
                        $"[XWearBatch] export material shader='{exportMaterial.shader.name}' "
                            + $"baseColor={baseColor}"
                    );
                }

                var item = new PackageWindowContent.ExportItem
                {
                    targetGameObject = root,
                    licenseContent = new XResourceLicense.LicenseContent
                    {
                        itemName = itemName,
                        author = string.Empty,
                        licenseType = XResourceLicense.LicenseType.Url,
                        licenseUrls = new List<string>(),
                    },
                };

                var options = new ExportContextV2.ExportOptions
                {
                    exclusionMode = ExportContextV2.ExportOptions.GameObjectExclusionMode.None,
                    allTextureAreReadable = false,
                };

                try
                {
                    Debug.Log($"[XWearBatch] exporting to {outPath} ...");
                    EditorExporterUtilV2.ExecuteExport(
                        outPath,
                        item,
                        new List<PackageWindowContent.ExportItem>(),
                        XFileType.Wear,
                        new EditorAssetProvider(),
                        options
                    );
                }
                finally
                {
                    accessoryRoot.useDefaultParent = previousUseDefaultParent;
                    accessoryRoot.defaultParent = previousDefaultParent;

                    if (meshRenderer != null)
                    {
                        meshRenderer.sharedMaterial = displayMaterial ?? originalMaterial;
                    }

                    if (exportMaterial != null)
                    {
                        UnityEngine.Object.DestroyImmediate(exportMaterial);
                    }
                }

                var fi = new FileInfo(outPath);
                if (!fi.Exists || fi.Length == 0)
                {
                    throw new Exception($"Export produced no data at {outPath}");
                }

                Debug.Log($"[XWearBatch] SUCCESS {outPath} bytes={fi.Length}");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[XWearBatch] FAILED: {e}");
                Console.Error.WriteLine(e);
                EditorApplication.Exit(1);
            }
        }

        internal static Material CreateMToonMaterial(
            Color baseColor,
            string shaderName,
            string materialName,
            string saveAssetPath,
            bool doubleSided = true
        )
        {
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                throw new Exception($"Shader not found: {shaderName}");
            }

            var material = new Material(shader) { name = materialName };

            if (material.HasProperty("_Color"))
            {
                material.SetColor("_Color", baseColor);
            }

            if (material.HasProperty("_ShadeColor"))
            {
                var shade = new Color(baseColor.r * 0.45f, baseColor.g * 0.42f, baseColor.b * 0.62f, 1f);
                material.SetColor("_ShadeColor", shade);
            }

            if (material.HasProperty("_ShadingToonyFactor"))
            {
                material.SetFloat("_ShadingToonyFactor", 0.9f);
            }

            if (material.HasProperty("_ShadingShiftFactor"))
            {
                material.SetFloat("_ShadingShiftFactor", -0.05f);
            }

            if (material.HasProperty("_GiEqualization"))
            {
                material.SetFloat("_GiEqualization", 0.9f);
            }

            if (material.HasProperty("_OutlineWidthMode"))
            {
                material.SetFloat("_OutlineWidthMode", 0f);
            }

            if (material.HasProperty("_DoubleSided"))
            {
                // Ribbon-shaped accessories are open shells: single-sided rendering makes the
                // outer half of the bow vanish from one viewing direction.
                material.SetFloat("_DoubleSided", doubleSided ? 1f : 0f);
            }

            if (material.HasProperty("_M_CullMode"))
            {
                material.SetFloat("_M_CullMode", doubleSided ? 0f : 2f);
            }

            if (!string.IsNullOrEmpty(saveAssetPath))
            {
                var dir = Path.GetDirectoryName(saveAssetPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                AssetDatabase.DeleteAsset(saveAssetPath);
                AssetDatabase.CreateAsset(material, saveAssetPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                material = AssetDatabase.LoadAssetAtPath<Material>(saveAssetPath);
            }

            return material;
        }

        private static string GetArg(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            if (index >= 0 && index + 1 < args.Length)
            {
                return args[index + 1];
            }

            return null;
        }

        private static GameObject FindExportRoot(Scene scene)
        {
            var roots = scene.GetRootGameObjects();
            var withAccessoryRoot = roots.FirstOrDefault(x => x.GetComponent<AccessoryRootComponent>() != null);
            if (withAccessoryRoot != null)
            {
                return withAccessoryRoot;
            }

            // Fall back to the bow model if the component is missing.
            return roots.FirstOrDefault(x => x.name.IndexOf("bow", StringComparison.OrdinalIgnoreCase) >= 0)
                ?? roots.FirstOrDefault(x => x.GetComponentsInChildren<Renderer>(true).Length > 0);
        }

        private static void LogHierarchy(Transform transform, int depth)
        {
            var indent = new string(' ', depth * 2);
            var components = transform
                .GetComponents<Component>()
                .Where(x => x != null)
                .Select(x => x.GetType().Name);
            Debug.Log(
                $"[XWearBatch] {indent}- {transform.name} pos={transform.position} "
                    + $"rot={transform.eulerAngles} scale={transform.localScale} "
                    + $"components=[{string.Join(", ", components)}]"
            );

            var renderer = transform.GetComponent<Renderer>();
            if (renderer != null)
            {
                LogRenderer(renderer, indent + "  ");
            }

            foreach (Transform child in transform)
            {
                LogHierarchy(child, depth + 1);
            }
        }

        private static void LogRenderer(Renderer renderer, string indent)
        {
            var mesh = renderer switch
            {
                SkinnedMeshRenderer smr => smr.sharedMesh,
                MeshRenderer mr => mr.GetComponent<MeshFilter>()?.sharedMesh,
                _ => null,
            };

            Debug.Log(
                $"[XWearBatch] {indent}Renderer {renderer.GetType().Name} mesh={(mesh == null ? "null" : mesh.name)} "
                    + $"verts={(mesh == null ? 0 : mesh.vertexCount)} subMeshes={(mesh == null ? 0 : mesh.subMeshCount)} "
                    + $"materials={renderer.sharedMaterials.Length} worldBounds={renderer.bounds}"
            );

            foreach (var material in renderer.sharedMaterials)
            {
                if (material == null)
                {
                    Debug.Log($"[XWearBatch] {indent}  material = NULL");
                    continue;
                }

                var shaderName = material.shader == null ? "null" : material.shader.name;
                Debug.Log($"[XWearBatch] {indent}  material '{material.name}' shader='{shaderName}'");

                var count = material.shader == null ? 0 : material.shader.GetPropertyCount();
                for (var i = 0; i < count; i++)
                {
                    if (material.shader.GetPropertyType(i) != UnityEngine.Rendering.ShaderPropertyType.Texture)
                    {
                        continue;
                    }

                    var propertyName = material.shader.GetPropertyName(i);
                    var texture = material.GetTexture(propertyName);
                    if (texture == null)
                    {
                        continue;
                    }

                    var assetPath = AssetDatabase.GetAssetPath(texture);
                    Debug.Log(
                        $"[XWearBatch] {indent}    tex[{propertyName}]='{texture.name}' "
                            + $"type={texture.GetType().Name} path='{assetPath}' "
                            + $"readable={(texture is Texture2D t2 ? t2.isReadable.ToString() : "n/a")} "
                            + $"size={texture.width}x{texture.height}"
                    );
                }
            }
        }
    }
}
