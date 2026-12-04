using System;
using System.Collections.Generic;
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
    /// <summary>
    /// Shared avatar repair used by both the editor menu and the batch build runner.
    /// VRChat runs on the built-in render pipeline, while this project is URP and the VRM
    /// imported URP MToon materials, so the avatar renders magenta in VRChat.
    /// </summary>
    public static class CirnoAvatarFixer
    {
        private const string UrpPrefix = "VRM10/Universal Render Pipeline/";
        private const string MaterialFolder = "Assets/Materials/Cirno";
        private const float TargetHeight = 1.45f;

        public static GameObject FindAvatar()
        {
            if (Selection.activeGameObject != null)
            {
                var selected = Selection.activeGameObject.GetComponentInParent<VRCAvatarDescriptor>();
                if (selected != null)
                {
                    return selected.gameObject;
                }
            }

            return UnityEngine
                .Object.FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None)
                .FirstOrDefault()?.gameObject;
        }

        public static void ApplyAll(GameObject avatar, float heightMultiplier = 1f)
        {
            if (avatar == null)
            {
                throw new ArgumentNullException(nameof(avatar));
            }

            SwitchToBuiltInPipeline();
            var converted = ConvertMaterials(avatar);
            RescaleArmature(avatar, heightMultiplier);
            FixDescriptor(avatar);

            EditorSceneManager.MarkSceneDirty(avatar.scene);
            EditorSceneManager.SaveScene(avatar.scene);
            AssetDatabase.SaveAssets();

            Debug.Log(
                $"[CirnoFix] done: materials converted={converted}, scene saved={avatar.scene.path}"
            );
        }

        public static void SwitchToBuiltInPipeline()
        {
            if (GraphicsSettings.defaultRenderPipeline != null)
            {
                var previous = GraphicsSettings.defaultRenderPipeline;
                GraphicsSettings.defaultRenderPipeline = null;
                Debug.Log($"[CirnoFix] pipeline: {previous.name} -> Built-in");
            }

            var currentLevel = QualitySettings.GetQualityLevel();
            for (var i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                if (QualitySettings.renderPipeline != null)
                {
                    QualitySettings.renderPipeline = null;
                }
            }

            QualitySettings.SetQualityLevel(currentLevel, false);
        }

        public static int ConvertMaterials(GameObject avatar)
        {
            var converted = new Dictionary<Material, Material>();
            Directory.CreateDirectory(MaterialFolder);

            foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                var changed = false;

                for (var i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    if (source == null || !source.shader.name.StartsWith(UrpPrefix))
                    {
                        continue;
                    }

                    if (!converted.TryGetValue(source, out var target))
                    {
                        var builtInName = "VRM10/" + source.shader.name.Substring(UrpPrefix.Length);
                        var shader = Shader.Find(builtInName);
                        if (shader == null)
                        {
                            Debug.LogWarning($"[CirnoFix] shader '{builtInName}' not found");
                            continue;
                        }

                        target = new Material(shader) { name = source.name };
                        CopyMaterialProperties(source, target);

                        var path = $"{MaterialFolder}/{source.name}.mat";
                        AssetDatabase.DeleteAsset(path);
                        AssetDatabase.CreateAsset(target, path);
                        converted[source] = target;
                    }

                    materials[i] = target;
                    changed = true;
                }

                if (changed)
                {
                    renderer.sharedMaterials = materials;
                }
            }

            AssetDatabase.SaveAssets();
            return converted.Count;
        }

        private static void CopyMaterialProperties(Material source, Material target)
        {
            var shader = source.shader;
            for (var i = 0; i < shader.GetPropertyCount(); i++)
            {
                var name = shader.GetPropertyName(i);
                if (!target.HasProperty(name))
                {
                    continue;
                }

                switch (shader.GetPropertyType(i))
                {
                    case UnityEngine.Rendering.ShaderPropertyType.Color:
                        target.SetColor(name, source.GetColor(name));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Vector:
                        target.SetVector(name, source.GetVector(name));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Float:
                    case UnityEngine.Rendering.ShaderPropertyType.Range:
                        target.SetFloat(name, source.GetFloat(name));
                        break;
                    case UnityEngine.Rendering.ShaderPropertyType.Texture:
                        target.SetTexture(name, source.GetTexture(name));
                        target.SetTextureScale(name, source.GetTextureScale(name));
                        target.SetTextureOffset(name, source.GetTextureOffset(name));
                        break;
                }
            }

            target.shaderKeywords = source.shaderKeywords;
            target.renderQueue = source.renderQueue;
            target.globalIlluminationFlags = source.globalIlluminationFlags;
        }

        private static bool TryGetBone(GameObject avatar, HumanBodyBones bone, out Transform result)
        {
            var animator = avatar.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
            {
                result = animator.GetBoneTransform(bone);
                if (result != null)
                {
                    return true;
                }
            }

            var vrm = avatar.GetComponent<Vrm10Instance>();
            if (vrm != null && vrm.TryGetBoneTransform(bone, out result))
            {
                return true;
            }

            result = null;
            return false;
        }

        public static void RescaleArmature(GameObject avatar, float heightMultiplier = 1f)
        {
            if (!TryGetBone(avatar, HumanBodyBones.Head, out var head))
            {
                Debug.LogWarning("[CirnoFix] head bone not resolved, scale untouched");
                return;
            }

            var armature = avatar.transform.Find("Root");

            // The skinned mesh lives on the avatar root, so a scale on the armature alone
            // stretches the skinning instead of the avatar: keep the scale on the root.
            if (armature != null && armature.localScale != Vector3.one)
            {
                avatar.transform.localScale = Vector3.Scale(
                    avatar.transform.localScale,
                    armature.localScale
                );
                armature.localScale = Vector3.one;
            }

            var measured = head.position.y * 1.15f;
            var target = TargetHeight * heightMultiplier;
            var factor = target / measured;
            if (Mathf.Abs(factor - 1f) > 0.005f)
            {
                avatar.transform.localScale = avatar.transform.localScale * factor;
            }

            var finalHeight = measured * factor;
            Debug.Log(
                $"[CirnoFix] height {measured:F2} -> {finalHeight:F2} m (x{factor:F3}), "
                    + $"rootScale={avatar.transform.localScale}"
            );
        }

        public static void FixDescriptor(GameObject avatar)
        {
            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            if (descriptor == null)
            {
                return;
            }

            if (TryGetBone(avatar, HumanBodyBones.Head, out var head))
            {
                // VRChat uses ViewPosition as a plain height value (it does not multiply by the
                // avatar root scale), so store the world-space eye point. The offsets scale with
                // the avatar so the camera stays just in front of the face at any size.
                var height = head.position.y * 1.15f;
                var viewWorld =
                    head.position
                    + avatar.transform.forward * (height * 0.05f)
                    + avatar.transform.up * (height * 0.004f);
                descriptor.ViewPosition = viewWorld;
                Debug.Log(
                    $"[CirnoFix] ViewPosition(world)={descriptor.ViewPosition} headWorld={head.position}"
                );
            }

            var so = new SerializedObject(descriptor);
            so.FindProperty("enableEyeLook").boolValue = true;

            if (
                TryGetBone(avatar, HumanBodyBones.LeftEye, out var leftEye)
                && TryGetBone(avatar, HumanBodyBones.RightEye, out var rightEye)
            )
            {
                so.FindProperty("customEyeLookSettings.leftEye").objectReferenceValue = leftEye;
                so.FindProperty("customEyeLookSettings.rightEye").objectReferenceValue = rightEye;

                var straight = so.FindProperty("customEyeLookSettings.eyesLookingStraight");
                if (straight != null)
                {
                    straight.FindPropertyRelative("left").quaternionValue = leftEye.localRotation;
                    straight.FindPropertyRelative("right").quaternionValue = rightEye.localRotation;
                }
            }

            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}




