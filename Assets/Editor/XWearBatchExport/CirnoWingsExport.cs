using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using XWear.IO.Editor;
using XWear.IO.Runtime.Components.AccessoryRoot;
using XWear.IO.Runtime.Exporter;
using XWear.IO.Runtime.Licensing;
using XWear.XWearPackage.Editor.Exporter;
using XWear.XWearPackage.Editor.Window;

namespace XWearBatchExport
{
    /// <summary>
    /// Builds Cirno's ice-crystal wings procedurally (six faceted crystals, three per side),
    /// gives them a translucent double-sided MToon material and exports them as an XWear
    /// accessory attached to the chest bone.
    /// </summary>
    public static class CirnoWingsExport
    {
        // Wing layout in metres, authored for the right side and mirrored for the left.
        // Each crystal has its own base point on the back plus a small stand-off along its own
        // axis, so the shards read as separate spikes instead of one merged claw.
        private static readonly (
            float elevation,
            float length,
            float width,
            float thickness,
            Vector3 basePoint,
            float standOff
        )[] Shards =
        {
            (46f, 0.44f, 0.075f, 0.064f, new Vector3(0.040f, 0.075f, -0.090f), 0.030f),
            (12f, 0.37f, 0.062f, 0.053f, new Vector3(0.085f, 0.008f, -0.105f), 0.030f),
            (-18f, 0.26f, 0.048f, 0.041f, new Vector3(0.065f, -0.058f, -0.105f), 0.025f),
        };

        private const float SweepBackDegrees = 28f;

        public static void Run()
        {
            try
            {
                var cmdArgs = Environment.GetCommandLineArgs();
                var outPath = Path.GetFullPath(
                    GetArg(cmdArgs, "-xwearOut") ?? Path.Combine("Export", "Cirno_Wings.xwear")
                );
                var itemName = GetArg(cmdArgs, "-xwearName") ?? "Cirno_IceWings";
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));

                // Nothing in the scene is needed; an empty scene keeps the export clean.
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

                var root = new GameObject("Cirno_IceWings");
                var mesh = BuildMesh();
                root.AddComponent<MeshFilter>().sharedMesh = mesh;

                var material = CreateIceMaterial();
                var renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;

                var accessoryRoot = root.AddComponent<AccessoryRootComponent>();
                accessoryRoot.useDefaultParent = true;
                accessoryRoot.defaultParent = HumanBodyBones.Chest;

                Debug.Log(
                    $"[Wings] mesh verts={mesh.vertexCount} tris={mesh.triangles.Length / 3} "
                        + $"bounds={mesh.bounds}"
                );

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
                    Debug.Log($"[Wings] exporting to {outPath} ...");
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
                    UnityEngine.Object.DestroyImmediate(root);
                    UnityEngine.Object.DestroyImmediate(mesh);
                    UnityEngine.Object.DestroyImmediate(material);
                }

                var fi = new FileInfo(outPath);
                if (!fi.Exists || fi.Length == 0)
                {
                    throw new Exception($"export produced no data at {outPath}");
                }

                Debug.Log($"[Wings] SUCCESS {outPath} bytes={fi.Length}");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Wings] FAILED: {e}");
                EditorApplication.Exit(1);
            }
        }

        private static Mesh BuildMesh()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var shardAxes = new List<(int startTriangle, Vector3 origin, Vector3 direction)>();

            foreach (var side in new[] { 1f, -1f })
            {
                var sweep = Quaternion.Euler(0f, SweepBackDegrees * side, 0f);

                foreach (var shard in Shards)
                {
                    var radians = shard.elevation * Mathf.Deg2Rad;
                    var direction = new Vector3(
                        Mathf.Cos(radians) * side,
                        Mathf.Sin(radians),
                        0f
                    ).normalized;
                    var rotation = sweep * Quaternion.FromToRotation(Vector3.up, direction);

                    // Separate base per crystal, then push the whole shard a little further along
                    // its own axis so neighbouring crystals keep a visible gap.
                    var basePoint = new Vector3(
                        shard.basePoint.x * side,
                        shard.basePoint.y,
                        shard.basePoint.z
                    );
                    var origin = basePoint + (rotation * Vector3.up) * shard.standOff;

                    var startTriangle = triangles.Count;
                    AddCrystal(
                        vertices,
                        triangles,
                        origin,
                        rotation,
                        shard.length,
                        shard.width,
                        shard.thickness
                    );
                    shardAxes.Add((startTriangle, origin, rotation * Vector3.up));
                }
            }

            var flipped = FixWinding(vertices, triangles, shardAxes);
            Debug.Log($"[Wings] winding fixed on {flipped} triangles");

            // Shared vertices keep the normals smooth, so the facets blend softly instead of
            // reading as hard edges.
            var mesh = new Mesh { name = "Cirno_IceWings" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Makes every triangle wind so that its face normal points away from the crystal's
        /// axis. Building the facets by hand leaves some of them inside-out otherwise.
        /// </summary>
        private static int FixWinding(
            List<Vector3> vertices,
            List<int> triangles,
            List<(int startTriangle, Vector3 origin, Vector3 direction)> shardAxes
        )
        {
            var flipped = 0;
            for (var shardIndex = 0; shardIndex < shardAxes.Count; shardIndex++)
            {
                var (startTriangle, origin, direction) = shardAxes[shardIndex];
                var endTriangle = shardIndex + 1 < shardAxes.Count
                    ? shardAxes[shardIndex + 1].startTriangle
                    : triangles.Count;

                for (var t = startTriangle; t < endTriangle; t += 3)
                {
                    var a = vertices[triangles[t]];
                    var b = vertices[triangles[t + 1]];
                    var c = vertices[triangles[t + 2]];
                    var center = (a + b + c) / 3f;

                    var along = Vector3.Dot(center - origin, direction);
                    var axisPoint = origin + direction * along;

                    var normal = Vector3.Cross(b - a, c - a);
                    if (normal.sqrMagnitude < 1e-12f)
                    {
                        continue;
                    }

                    if (Vector3.Dot(normal, center - axisPoint) < 0f)
                    {
                        (triangles[t + 1], triangles[t + 2]) = (triangles[t + 2], triangles[t + 1]);
                        flipped++;
                    }
                }
            }

            return flipped;
        }

        /// <summary>
        /// One faceted crystal: pointed base, two six-sided sections, pointed tip.
        /// Local space: base tip at the origin, shaft along +Y, unit length scaled by caller.
        /// </summary>
        private static void AddCrystal(
            List<Vector3> vertices,
            List<int> triangles,
            Vector3 origin,
            Quaternion rotation,
            float length,
            float width,
            float thickness
        )
        {
            const int sides = 16;
            var start = vertices.Count;

            Vector3 Transform(Vector3 local) => origin + rotation * local;

            // base tip, then one ring per profile step, then the top tip
            vertices.Add(Transform(Vector3.zero));

            var ringStart = new int[Profile.Length];
            for (var ring = 0; ring < Profile.Length; ring++)
            {
                ringStart[ring] = vertices.Count;
                var (t, radiusScale) = Profile[ring];
                for (var i = 0; i < sides; i++)
                {
                    var angle = Mathf.PI * 2f * i / sides;
                    vertices.Add(
                        Transform(
                            new Vector3(
                                Mathf.Cos(angle) * width * 0.5f * radiusScale,
                                length * t,
                                Mathf.Sin(angle) * thickness * 0.5f * radiusScale
                            )
                        )
                    );
                }
            }

            vertices.Add(Transform(new Vector3(0f, length, 0f)));
            var tip = vertices.Count - 1;

            // base cone
            for (var i = 0; i < sides; i++)
            {
                var current = ringStart[0] + i;
                var next = ringStart[0] + (i + 1) % sides;
                triangles.Add(start);
                triangles.Add(next);
                triangles.Add(current);
            }

            // shaft between consecutive rings
            for (var ring = 0; ring + 1 < Profile.Length; ring++)
            {
                for (var i = 0; i < sides; i++)
                {
                    var lowerCurrent = ringStart[ring] + i;
                    var lowerNext = ringStart[ring] + (i + 1) % sides;
                    var upperCurrent = ringStart[ring + 1] + i;
                    var upperNext = ringStart[ring + 1] + (i + 1) % sides;

                    triangles.Add(lowerCurrent);
                    triangles.Add(lowerNext);
                    triangles.Add(upperNext);

                    triangles.Add(lowerCurrent);
                    triangles.Add(upperNext);
                    triangles.Add(upperCurrent);
                }
            }

            // tip cone from the last ring
            var lastRing = ringStart[Profile.Length - 1];
            for (var i = 0; i < sides; i++)
            {
                var current = lastRing + i;
                var next = lastRing + (i + 1) % sides;
                triangles.Add(current);
                triangles.Add(next);
                triangles.Add(tip);
            }
        }

        // (position along the crystal, radius relative to the widest point)
        private static readonly (float t, float radiusScale)[] Profile =
        {
            (0.16f, 1.00f),
            (0.36f, 0.95f),
            (0.56f, 0.80f),
            (0.74f, 0.55f),
        };

        private static Material CreateIceMaterial()
        {
            var shader = Shader.Find("VRM10/MToon10");
            if (shader == null)
            {
                throw new Exception("VRM10/MToon10 shader not found");
            }

            var material = new Material(shader) { name = "M_IceCrystal" };

            var ice = new Color(0.55f, 0.78f, 1f, 0.42f);
            var iceShade = new Color(0.26f, 0.45f, 0.82f, 0.42f);

            material.SetColor("_Color", ice);
            material.SetColor("_ShadeColor", iceShade);
            material.SetFloat("_ShadingToonyFactor", 0.85f);
            material.SetFloat("_ShadingShiftFactor", -0.1f);
            material.SetFloat("_GiEqualization", 0.8f);

            // Icy rim so the facets catch light.
            material.SetColor("_RimColor", new Color(0.85f, 0.95f, 1f, 1f));
            material.SetFloat("_RimFresnelPower", 3f);
            material.SetFloat("_RimLightingMix", 0.55f);
            material.SetColor("_EmissionColor", new Color(0.02f, 0.05f, 0.10f, 1f));

            // Transparent with depth write (MToon alphaMode 3). Without depth writes the inner
            // back faces of a crystal sort against the outer ones and produce patchy bands.
            // Plain MToon10 "Transparent" (alphaMode 2 = glTF BLEND). alphaMode 3
            // (TransparentWithZWrite) requires the _TransparentWithZWrite flag to be 1; leaving
            // that pair inconsistent is what VRoid chokes on, so stick to the safe combination.
            material.SetFloat("_AlphaMode", 2f);
            material.SetFloat("_TransparentWithZWrite", 0f);
            material.SetFloat("_DoubleSided", 0f);
            material.SetFloat("_M_CullMode", 2f);
            material.SetFloat("_M_SrcBlend", 5f);
            material.SetFloat("_M_DstBlend", 10f);
            material.SetFloat("_M_ZWrite", 0f);
            material.SetFloat("_M_AlphaToMask", 0f);
            material.renderQueue = 3000;

            ValidateMToonState(material);
            return material;
        }

        /// <summary>
        /// Rejects alphaMode / blend / depth combinations that MToon10 consumers reject.
        /// </summary>
        private static void ValidateMToonState(Material material)
        {
            var alphaMode = Mathf.RoundToInt(material.GetFloat("_AlphaMode"));
            var transparentWithZWrite = Mathf.RoundToInt(
                material.GetFloat("_TransparentWithZWrite")
            );
            var zWrite = Mathf.RoundToInt(material.GetFloat("_M_ZWrite"));
            var srcBlend = Mathf.RoundToInt(material.GetFloat("_M_SrcBlend"));
            var dstBlend = Mathf.RoundToInt(material.GetFloat("_M_DstBlend"));

            var ok = alphaMode switch
            {
                0 => transparentWithZWrite == 0 && zWrite == 1 && srcBlend == 1 && dstBlend == 0,
                1 => transparentWithZWrite == 0 && zWrite == 1,
                2 => transparentWithZWrite == 0 && zWrite == 0 && srcBlend == 5 && dstBlend == 10,
                3 => transparentWithZWrite == 1 && zWrite == 1,
                _ => false,
            };

            Debug.Log(
                $"[Wings] MToon state: alphaMode={alphaMode} transparentWithZWrite={transparentWithZWrite} "
                    + $"zWrite={zWrite} blend={srcBlend}/{dstBlend} queue={material.renderQueue}"
            );

            if (!ok)
            {
                throw new Exception(
                    $"Inconsistent MToon10 material state: alphaMode={alphaMode}, "
                        + $"transparentWithZWrite={transparentWithZWrite}, zWrite={zWrite}, "
                        + $"blend={srcBlend}/{dstBlend}"
                );
            }
        }

        private static string GetArg(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}











