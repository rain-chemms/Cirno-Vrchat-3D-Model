using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Dynamics.PhysBone.Components;
using XWear.IO.Editor;
using XWear.IO.Runtime.Components.AccessoryRoot;
using XWear.IO.Runtime.Exporter;
using XWear.IO.Runtime.Licensing;
using XWear.XWearPackage.Editor.Exporter;
using XWear.XWearPackage.Editor.Window;

namespace XWearBatchExport
{
    /// <summary>
    /// Builds a skinned, spring-boned version of the bow and exports it as XWear.
    ///
    /// The bow mesh is a set of thin ribbon pieces: two loop layers, a knot and two hanging
    /// tails (verified with a connected component probe). The tails are the vertices below
    /// z = -0.0008 in mesh space, split left/right. Each tail gets a 3-bone chain driven by a
    /// VRChat PhysBone, which the XWear exporter records as a swing parameter set.
    /// </summary>
    public static class BowSpringExport
    {
        private const string ScenePath = "Assets/Scenes/SampleScene.unity";

        // Mesh space (millimetres); the root object carries a x100 scale.
        private static readonly Vector3 Knot = new(0f, 0f, 0.0002f);
        private static readonly Vector3 TailLeft1 = new(-0.00085f, 0f, -0.00075f);
        private static readonly Vector3 TailLeft2 = new(-0.00105f, 0f, -0.00160f);
        private static readonly Vector3 TailLeft3 = new(-0.00095f, 0f, -0.00215f);
        private static readonly Vector3 TailLeftTip = new(-0.00060f, 0f, -0.00260f);

        private const float TailStartZ = -0.00075f;
        private const float TailTipZ = -0.00260f;

        public static void Run()
        {
            try
            {
                var cmdArgs = Environment.GetCommandLineArgs();
                var outPath = Path.GetFullPath(
                    GetArg(cmdArgs, "-xwearOut") ?? Path.Combine("Export", "Bow_Spring.xwear")
                );
                var itemName = GetArg(cmdArgs, "-xwearName") ?? "Bow";
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));

                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var source = scene
                    .GetRootGameObjects()
                    .First(x => x.name.IndexOf("bow", StringComparison.OrdinalIgnoreCase) >= 0);

                var sourceRenderer = source.GetComponent<MeshRenderer>();
                var sourceMesh =
                    sourceRenderer.GetComponent<MeshFilter>().sharedMesh
                    ?? throw new Exception("source mesh missing");
                var sourceMaterial = sourceRenderer.sharedMaterial;

                Debug.Log(
                    $"[Spring] source '{source.name}' mesh='{sourceMesh.name}' verts={sourceMesh.vertexCount}"
                );

                var root = BuildRig(source, sourceMesh, out var boneCount);

                ValidateSkinning(root);

                // Canonical MToon name for the archive (VRoid/UniVRM); the object is temporary,
                // so the built-in variant never needs to render in this URP project.
                var baseColor = new Color(0.0398504f, 0.12214922f, 1f, 1f);
                if (sourceMaterial != null)
                {
                    if (sourceMaterial.HasProperty("_BaseColor"))
                    {
                        baseColor = sourceMaterial.GetColor("_BaseColor");
                    }
                    else if (sourceMaterial.HasProperty("_Color"))
                    {
                        baseColor = sourceMaterial.GetColor("_Color");
                    }
                }

                // Lighten the ribbon: blend the source colour toward white and write it back to the
                // material asset so the Unity editor view matches what gets exported.
                var lightenArg = GetArg(cmdArgs, "-lighten");
                var lighten = string.IsNullOrEmpty(lightenArg) ? 0.45f : float.Parse(lightenArg);
                var lightColor = Color.Lerp(baseColor, Color.white, Mathf.Clamp01(lighten));
                var shadeColor = new Color(
                    lightColor.r * 0.45f,
                    lightColor.g * 0.42f,
                    lightColor.b * 0.62f,
                    1f
                );

                var materialAsset = AssetDatabase.LoadAssetAtPath<Material>(
                    "Assets/Materials/M_Ribbon_MToon.mat"
                );
                if (materialAsset != null)
                {
                    if (lighten > 0f)
                    {
                        if (materialAsset.HasProperty("_Color"))
                        {
                            materialAsset.SetColor("_Color", lightColor);
                        }

                        if (materialAsset.HasProperty("_ShadeColor"))
                        {
                            materialAsset.SetColor("_ShadeColor", shadeColor);
                        }
                    }

                    // The ribbon is an open shell, so the scene material must be double sided too.
                    if (materialAsset.HasProperty("_DoubleSided"))
                    {
                        materialAsset.SetFloat("_DoubleSided", 1f);
                    }

                    if (materialAsset.HasProperty("_M_CullMode"))
                    {
                        materialAsset.SetFloat("_M_CullMode", 0f);
                    }

                    EditorUtility.SetDirty(materialAsset);
                    AssetDatabase.SaveAssets();
                    Debug.Log($"[Spring] material colour {baseColor} -> {lightColor} (lighten={lighten}), double sided");
                }

                baseColor = lightColor;

                var material = XWearBatchExporter.CreateMToonMaterial(
                    baseColor,
                    "VRM10/MToon10",
                    "M_Ribbon_MToon",
                    null
                );                var smr = root.GetComponent<SkinnedMeshRenderer>();
                smr.sharedMaterial = material;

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
                    Debug.Log($"[Spring] exporting to {outPath} ...");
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
                    UnityEngine.Object.DestroyImmediate(material);
                }

                var fi = new FileInfo(outPath);
                if (!fi.Exists || fi.Length == 0)
                {
                    throw new Exception($"export produced no data at {outPath}");
                }

                Debug.Log($"[Spring] SUCCESS {outPath} bytes={fi.Length} bones={boneCount}");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Spring] FAILED: {e}");
                EditorApplication.Exit(1);
            }
        }

        private static GameObject BuildRig(GameObject source, Mesh sourceMesh, out int boneCount)
        {
            var root = new GameObject("Bow");
            root.transform.position = source.transform.position;
            root.transform.rotation = source.transform.rotation;
            root.transform.localScale = source.transform.localScale;

            // --- bones -------------------------------------------------------------
            var boneRoot = MakeBone("BowRoot", root.transform, Knot, Vector3.zero);
            var left1 = MakeBone("TailL1", boneRoot, TailLeft1, Knot);
            var left2 = MakeBone("TailL2", left1, TailLeft2, TailLeft1);
            var left3 = MakeBone("TailL3", left2, TailLeft3, TailLeft2);
            var right1 = MakeBone("TailR1", boneRoot, Mirror(TailLeft1), Knot);
            var right2 = MakeBone("TailR2", right1, Mirror(TailLeft2), Mirror(TailLeft1));
            var right3 = MakeBone("TailR3", right2, Mirror(TailLeft3), Mirror(TailLeft2));

            var bones = new[] { boneRoot, left1, left2, left3, right1, right2, right3 };
            boneCount = bones.Length;

            // --- skinned mesh ------------------------------------------------------
            var mesh = UnityEngine.Object.Instantiate(sourceMesh);
            mesh.name = sourceMesh.name + "_Spring";

            var vertices = mesh.vertices;
            var weights = new BoneWeight[vertices.Length];
            for (var i = 0; i < vertices.Length; i++)
            {
                weights[i] = ComputeWeight(vertices[i]);
            }

            mesh.boneWeights = weights;

            var bindposes = new Matrix4x4[bones.Length];
            for (var i = 0; i < bones.Length; i++)
            {
                bindposes[i] = bones[i].worldToLocalMatrix * root.transform.localToWorldMatrix;
            }

            mesh.bindposes = bindposes;
            mesh.RecalculateBounds();

            var smr = root.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.bones = bones;
            smr.rootBone = boneRoot;
            smr.updateWhenOffscreen = true;

            // --- accessory root ----------------------------------------------------
            var accessoryRoot = root.AddComponent<AccessoryRootComponent>();
            accessoryRoot.useDefaultParent = true;
            accessoryRoot.defaultParent = HumanBodyBones.Head;

            // --- spring bones ------------------------------------------------------
            AddPhysBone(left1, TailLeftTip - TailLeft3, "TailL");
            AddPhysBone(right1, Mirror(TailLeftTip) - Mirror(TailLeft3), "TailR");

            var tailVerts = vertices.Count(v => v.z < TailStartZ);
            Debug.Log(
                $"[Spring] rig built: bones={bones.Length} tailVerts={tailVerts}/{vertices.Length}"
            );

            return root;
        }

        /// <summary>
        /// Bakes the skinned mesh at rest and with a tail bone rotated, proving the bind poses
        /// and weights actually deform the tails (a static render cannot show this).
        /// </summary>
        private static void ValidateSkinning(GameObject root)
        {
            var smr = root.GetComponent<SkinnedMeshRenderer>();
            var left1 = root.transform.Find("BowRoot/TailL1");
            var right1 = root.transform.Find("BowRoot/TailR1");

            var rest = new Mesh();
            smr.BakeMesh(rest);

            left1.localRotation = Quaternion.Euler(35f, 0f, 0f);
            right1.localRotation = Quaternion.Euler(35f, 0f, 0f);

            var bent = new Mesh();
            smr.BakeMesh(bent);

            var restVertices = rest.vertices;
            var bentVertices = bent.vertices;
            var maxDisplacement = 0f;
            var moved = 0;
            for (var i = 0; i < restVertices.Length; i++)
            {
                var delta = (bentVertices[i] - restVertices[i]).magnitude;
                maxDisplacement = Mathf.Max(maxDisplacement, delta);
                if (delta > 0.00005f)
                {
                    moved++;
                }
            }

            Debug.Log(
                $"[Spring] skin test: movedVertices={moved}/{restVertices.Length} "
                    + $"maxDisplacement={maxDisplacement:F5} (mesh units, x100 for world)"
            );

            left1.localRotation = Quaternion.identity;
            right1.localRotation = Quaternion.identity;

            UnityEngine.Object.DestroyImmediate(rest);
            UnityEngine.Object.DestroyImmediate(bent);
        }

        private static Vector3 Mirror(Vector3 v)
        {
            return new Vector3(-v.x, v.y, v.z);
        }

        private static Transform MakeBone(
            string boneName,
            Transform parent,
            Vector3 position,
            Vector3 parentPosition
        )
        {
            var bone = new GameObject(boneName).transform;
            bone.SetParent(parent, false);
            bone.localPosition = position - parentPosition;
            bone.localRotation = Quaternion.identity;
            bone.localScale = Vector3.one;
            return bone;
        }

        private static void AddPhysBone(Transform chainRoot, Vector3 tipOffset, string label)
        {
            var physBone = chainRoot.gameObject.AddComponent<VRCPhysBone>();
            physBone.rootTransform = chainRoot;
            physBone.endpointPosition = tipOffset;
            physBone.pull = 0.15f;
            physBone.spring = 0.75f;
            physBone.stiffness = 0.5f;
            physBone.gravity = 0.2f;
            physBone.gravityFalloff = 0f;
            physBone.immobile = 0.5f;
            physBone.radius = 0.01f;
            Debug.Log($"[Spring] PhysBone on '{label}' root={chainRoot.name} tip={tipOffset}");
        }

        /// <summary>
        /// Body bone for the loops/knot, tail chain bones for everything below the tail start,
        /// with a short blend at the junction so the ribbon does not crease.
        /// </summary>
        private static BoneWeight ComputeWeight(Vector3 vertex)
        {
            if (vertex.z >= TailStartZ)
            {
                return new BoneWeight { boneIndex0 = 0, weight0 = 1f };
            }

            var t = Mathf.Clamp01((TailStartZ - vertex.z) / (TailStartZ - TailTipZ));

            var isLeft = vertex.x < 0f;
            if (Mathf.Abs(vertex.x) < 0.0002f)
            {
                isLeft =
                    Vector3.Distance(vertex, TailLeft1)
                    <= Vector3.Distance(vertex, Mirror(TailLeft1));
            }

            var baseIndex = isLeft ? 1 : 4;
            var u = t * 3f;
            var segment = Mathf.Min((int)u, 2);
            var fraction = Mathf.Clamp01(u - segment);

            // Mathf.SmoothStep interpolates between two values; normalise first so the body
            // influence fades out over the first 18% of the tail.
            var blend = Mathf.Clamp01(t / 0.18f);
            var bodyWeight = 1f - Mathf.SmoothStep(0f, 1f, blend);
            var tailWeight = 1f - bodyWeight;

            var firstIndex = baseIndex + segment;
            var secondIndex = baseIndex + Mathf.Min(segment + 1, 2);
            var firstWeight = tailWeight * (1f - fraction);
            var secondWeight = tailWeight * fraction;

            var weight = new BoneWeight
            {
                boneIndex0 = 0,
                weight0 = bodyWeight,
                boneIndex1 = firstIndex,
                weight1 = firstWeight,
            };

            if (secondWeight > 0.0001f)
            {
                weight.boneIndex2 = secondIndex;
                weight.weight2 = secondWeight;
            }

            return weight;
        }

        private static string GetArg(string[] args, string name)
        {
            var index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }
    }
}
