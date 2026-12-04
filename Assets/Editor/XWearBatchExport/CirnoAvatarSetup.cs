using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UniVRM10;
using VRC.SDK3.Avatars.Components;

namespace XWearBatchExport
{
    /// <summary>
    /// Puts Cirno into a scene, configures the VRChat avatar descriptor (view position, eye look)
    /// and assigns a preview animator with a looping idle clip.
    /// </summary>
    public static class CirnoAvatarSetup
    {
        private const string VrmPath = "Assets/Models/Vrm/Cirno_VRM.vrm";
        private const string ScenePath = "Assets/Scenes/CirnoAvatar.unity";
        private const string ClipPath = "Assets/Animations/Cirno_Idle.anim";
        private const string ControllerPath = "Assets/Animators/Cirno_Preview.controller";
        private const string PreviewPath = "Export/Cirno_Avatar_preview.png";

        // Rest pose of this VRM is a T-pose; bring the arms down for the idle.
        private const float ArmDownLeft = 78f;
        private const float ArmDownRight = -78f;
        private const float ElbowLeft = -8f;
        private const float ElbowRight = 8f;

        public static void Run()
        {
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(VrmPath);
                if (prefab == null)
                {
                    throw new Exception($"no VRM prefab at {VrmPath}");
                }

                SwitchToBuiltInPipeline();

                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                instance.transform.position = Vector3.zero;
                instance.transform.rotation = Quaternion.identity;

                ConvertMaterialsForBuiltIn(instance);

                var vrm = instance.GetComponent<Vrm10Instance>();
                var animator = instance.GetComponent<Animator>();
                if (vrm == null || animator == null)
                {
                    throw new Exception("VRM instance or Animator missing on the prefab root");
                }

                Debug.Log(
                    $"[Avatar] instance='{instance.name}' avatar={(animator.avatar == null ? "null" : animator.avatar.name)} "
                        + $"isHuman={(animator.avatar != null && animator.avatar.isHuman)}"
                );

                var clip = BuildIdleClip(instance);
                var controller = BuildController(clip);
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;

                // Pose first: the VRM runtime re-applies its own armature scale, so measuring
                // before the pose settles reports the wrong height.
                clip.SampleAnimation(instance, 0f);
                NormalizeAvatarScale(instance, vrm, animator);

                ConfigureDescriptor(instance, vrm, animator);

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene, ScenePath);
                AssetDatabase.SaveAssets();
                Debug.Log($"[Avatar] scene saved: {ScenePath}");

                RenderPreview(instance);

                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Avatar] FAILED: {e}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// This VRM comes from an MMD conversion and imports about 0.5 m tall (centimetre scale
        /// baked into the armature). Scale the root so the avatar stands at a normal height;
        /// everything below (view position, framing) then works in metres.
        /// </summary>
        private static void NormalizeAvatarScale(
            GameObject instance,
            Vrm10Instance vrm,
            Animator animator
        )
        {
            if (!vrm.TryGetBoneTransform(HumanBodyBones.Head, out var head))
            {
                return;
            }

            var headHeight = head.position.y;
            var estimatedHeight = headHeight * 1.15f;
            Debug.Log(
                $"[Avatar] measured height={estimatedHeight:F3} m (head y={headHeight:F3})"
            );

            if (estimatedHeight >= 1.0f && estimatedHeight <= 2.2f)
            {
                return;
            }

            var factor = 1.45f / estimatedHeight;
            var armature = instance.transform.Find("Root");
            var target = armature != null ? armature : instance.transform;
            target.localScale = target.localScale * factor;
            Debug.Log(
                $"[Avatar] '{target.name}' scaled by {factor:F3} -> height≈1.45 m "
                    + $"(avatar root scale stays {instance.transform.lossyScale})"
            );
        }

        /// <summary>
        /// VRChat only supports the built-in render pipeline; URP shaders render magenta there.
        /// </summary>
        private static void SwitchToBuiltInPipeline()
        {
            if (GraphicsSettings.defaultRenderPipeline == null)
            {
                Debug.Log("[Avatar] render pipeline already built-in");
                return;
            }

            var previous = GraphicsSettings.defaultRenderPipeline;
            GraphicsSettings.defaultRenderPipeline = null;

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
            AssetDatabase.SaveAssets();
            Debug.Log(
                $"[Avatar] switched project to built-in pipeline (was '{previous.name}')"
            );
        }

        /// <summary>
        /// Rebuilds every URP MToon material as the built-in MToon equivalent, copying colours,
        /// floats, textures and keywords, and assigns the new material assets to the renderers.
        /// </summary>
        private static void ConvertMaterialsForBuiltIn(GameObject instance)
        {
            const string urpPrefix = "VRM10/Universal Render Pipeline/";
            var converted = new Dictionary<Material, Material>();
            var folder = "Assets/Materials/Cirno";
            Directory.CreateDirectory(folder);

            foreach (var renderer in instance.GetComponentsInChildren<Renderer>(true))
            {
                var materials = renderer.sharedMaterials;
                var changed = false;
                for (var i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    if (source == null || !source.shader.name.StartsWith(urpPrefix))
                    {
                        continue;
                    }

                    if (!converted.TryGetValue(source, out var target))
                    {
                        var builtInName = source.shader.name.Substring(urpPrefix.Length);
                        var shader = Shader.Find(builtInName);
                        if (shader == null)
                        {
                            throw new Exception($"built-in shader '{builtInName}' not found");
                        }

                        target = new Material(shader) { name = source.name };
                        CopyMaterialProperties(source, target);

                        var path = $"{folder}/{source.name}.mat";
                        AssetDatabase.DeleteAsset(path);
                        AssetDatabase.CreateAsset(target, path);
                        converted[source] = target;
                        Debug.Log($"[Avatar] material {source.name}: {source.shader.name} -> {builtInName}");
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
            Debug.Log($"[Avatar] converted {converted.Count} materials to built-in MToon");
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

        private static void ConfigureDescriptor(
            GameObject instance,
            Vrm10Instance vrm,
            Animator animator
        )
        {
            var descriptor = instance.GetComponent<VRCAvatarDescriptor>();
            if (descriptor == null)
            {
                descriptor = instance.AddComponent<VRCAvatarDescriptor>();
            }

            descriptor.Name = "Cirno";
            descriptor.unityVersion = Application.unityVersion;
            descriptor.autoLocomotion = true;
            descriptor.autoFootsteps = false;

            if (!vrm.TryGetBoneTransform(HumanBodyBones.Head, out var head))
            {
                throw new Exception("head bone missing");
            }

            // View position: just in front of the eyes, expressed in avatar local space.
            var viewWorld =
                head.position + instance.transform.forward * 0.075f + instance.transform.up * 0.005f;
            descriptor.ViewPosition = instance.transform.InverseTransformPoint(viewWorld);

            var so = new SerializedObject(descriptor);
            so.FindProperty("ViewPosition").vector3Value = descriptor.ViewPosition;
            so.FindProperty("enableEyeLook").boolValue = true;

            var hasLeft = vrm.TryGetBoneTransform(HumanBodyBones.LeftEye, out var leftEye);
            var hasRight = vrm.TryGetBoneTransform(HumanBodyBones.RightEye, out var rightEye);
            if (hasLeft && hasRight)
            {
                var leftEyeProperty = so.FindProperty("customEyeLookSettings.leftEye");
                var rightEyeProperty = so.FindProperty("customEyeLookSettings.rightEye");
                if (leftEyeProperty != null)
                {
                    leftEyeProperty.objectReferenceValue = leftEye;
                }

                if (rightEyeProperty != null)
                {
                    rightEyeProperty.objectReferenceValue = rightEye;
                }

                // Straight-ahead poses anchor the eye tracking rig.
                var straight = so.FindProperty("customEyeLookSettings.eyesLookingStraight");
                if (straight != null)
                {
                    var left = straight.FindPropertyRelative("left");
                    var right = straight.FindPropertyRelative("right");
                    if (left != null)
                    {
                        left.quaternionValue = leftEye.localRotation;
                    }

                    if (right != null)
                    {
                        right.quaternionValue = rightEye.localRotation;
                    }
                }
            }
            else
            {
                so.FindProperty("enableEyeLook").boolValue = false;
            }

            var eyelidType = so.FindProperty("customEyeLookSettings.eyelidType");
            if (eyelidType != null)
            {
                eyelidType.enumValueIndex = 0;
            }

            // Jaw bone is absent on this VRM, so leave lip sync at the default.
            so.ApplyModifiedPropertiesWithoutUndo();

            Debug.Log(
                $"[Avatar] descriptor: viewPosition={descriptor.ViewPosition} "
                    + $"eyeLook=enabled eyes=({(hasLeft ? leftEye.name : "none")}, {(hasRight ? rightEye.name : "none")}) "
                    + $"avatarRig={(animator.avatar == null ? "null" : animator.avatar.name)}"
            );
        }

        private static AnimationClip BuildIdleClip(GameObject instance)
        {
            var clip = new AnimationClip { name = "Cirno_Idle", frameRate = 30f };
            var root = instance.transform;
            var vrm = instance.GetComponent<Vrm10Instance>();

            string PathOf(HumanBodyBones bone)
            {
                return vrm != null && vrm.TryGetBoneTransform(bone, out var t)
                    ? AnimationUtility.CalculateTransformPath(t, root)
                    : null;
            }

            Quaternion RestOf(HumanBodyBones bone)
            {
                return vrm != null && vrm.TryGetBoneTransform(bone, out var t)
                    ? t.localRotation
                    : Quaternion.identity;
            }

            // Rotations are authored as (bind rotation) * (offset), sampled into quaternion
            // curves. Euler-component curves get gimbal-mangled for large angles.
            void AddRotationCurves(
                HumanBodyBones bone,
                Func<float, Vector3> offsetDegrees
            )
            {
                var path = PathOf(bone);
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }

                var rest = RestOf(bone);
                var curves = new[]
                {
                    new AnimationCurve(),
                    new AnimationCurve(),
                    new AnimationCurve(),
                    new AnimationCurve(),
                };

                const int keyCount = 5;
                var samples = new Quaternion[keyCount];
                for (var i = 0; i < keyCount; i++)
                {
                    var t = i; // 1 second apart -> 4 s loop
                    samples[i] = rest * Quaternion.Euler(offsetDegrees(t));
                }

                // Keep the quaternion hemisphere consistent so component curves stay short.
                for (var i = 1; i < keyCount; i++)
                {
                    if (Quaternion.Dot(samples[i - 1], samples[i]) < 0f)
                    {
                        samples[i] = new Quaternion(
                            -samples[i].x,
                            -samples[i].y,
                            -samples[i].z,
                            -samples[i].w
                        );
                    }
                }

                for (var i = 0; i < keyCount; i++)
                {
                    var t = i;
                    curves[0].AddKey(new Keyframe(t, samples[i].x));
                    curves[1].AddKey(new Keyframe(t, samples[i].y));
                    curves[2].AddKey(new Keyframe(t, samples[i].z));
                    curves[3].AddKey(new Keyframe(t, samples[i].w));
                }

                foreach (var curve in curves)
                {
                    for (var i = 0; i < curve.length; i++)
                    {
                        AnimationUtility.SetKeyLeftTangentMode(
                            curve,
                            i,
                            AnimationUtility.TangentMode.Auto
                        );
                        AnimationUtility.SetKeyRightTangentMode(
                            curve,
                            i,
                            AnimationUtility.TangentMode.Auto
                        );
                    }
                }

                var names = new[] { "x", "y", "z", "w" };
                for (var i = 0; i < 4; i++)
                {
                    clip.SetCurve(path, typeof(Transform), $"localRotation.{names[i]}", curves[i]);
                }
            }

            const float twoPi = 2f * Mathf.PI;

            AddRotationCurves(
                HumanBodyBones.LeftUpperArm,
                t => new Vector3(0f, 0f, ArmDownLeft + 1.2f * Mathf.Sin(twoPi * t / 4f))
            );
            AddRotationCurves(
                HumanBodyBones.RightUpperArm,
                t => new Vector3(0f, 0f, ArmDownRight - 1.2f * Mathf.Sin(twoPi * t / 4f))
            );
            AddRotationCurves(
                HumanBodyBones.LeftLowerArm,
                t => new Vector3(0f, 0f, ElbowLeft + 0.8f * Mathf.Sin(twoPi * t / 4f + 0.5f))
            );
            AddRotationCurves(
                HumanBodyBones.RightLowerArm,
                t => new Vector3(0f, 0f, ElbowRight - 0.8f * Mathf.Sin(twoPi * t / 4f + 0.5f))
            );
            AddRotationCurves(
                HumanBodyBones.Chest,
                t => new Vector3(1.1f * Mathf.Sin(twoPi * t / 4f), 0f, 0f)
            );
            AddRotationCurves(
                HumanBodyBones.Spine,
                t => new Vector3(0.5f * Mathf.Sin(twoPi * t / 4f + 0.3f), 0f, 0f)
            );
            AddRotationCurves(
                HumanBodyBones.Head,
                t => new Vector3(
                    0.8f * Mathf.Sin(twoPi * t / 4f + 1.2f),
                    0.6f * Mathf.Sin(twoPi * t / 4f + 2.0f),
                    0f
                )
            );

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            Directory.CreateDirectory(Path.GetDirectoryName(ClipPath));
            AssetDatabase.DeleteAsset(ClipPath);
            AssetDatabase.CreateAsset(clip, ClipPath);
            Debug.Log(
                $"[Avatar] idle clip saved: {ClipPath} curves={AnimationUtility.GetCurveBindings(clip).Length}"
            );
            return clip;
        }
        private static AnimatorController BuildController(AnimationClip clip)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ControllerPath));
            AssetDatabase.DeleteAsset(ControllerPath);
            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

            var stateMachine = controller.layers[0].stateMachine;
            var state = stateMachine.AddState("Idle");
            state.motion = clip;
            state.writeDefaultValues = false;
            stateMachine.defaultState = state;

            controller.layers[0].name = "Base Layer";
            AssetDatabase.SaveAssets();
            Debug.Log($"[Avatar] controller saved: {ControllerPath} states=1");
            return controller;
        }

        private static void RenderPreview(GameObject instance)
        {
            // SkinnedMeshRenderer bounds are unreliable before the animator evaluates, so frame
            // the character from its head bone instead.
            var vrm = instance.GetComponent<Vrm10Instance>();
            var headY = 1.6f;
            if (vrm != null && vrm.TryGetBoneTransform(HumanBodyBones.Head, out var head))
            {
                headY = head.position.y;
            }

            Debug.Log(
                $"[Avatar] head world y={headY:F3} rootScale={instance.transform.lossyScale}"
            );

            var height = Mathf.Max(headY * 1.16f, 0.5f);
            var bounds = new Bounds(
                new Vector3(0f, height * 0.5f, 0f),
                new Vector3(height * 0.5f, height, height * 0.5f)
            );

            const int width = 900;
            const int heightPx = 1200;

            var center = bounds.center;
            var size = bounds.size;
            var aspect = (float)width / heightPx;

            var cameraObject = new GameObject("PreviewCamera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.11f, 0.13f, 1f);
            camera.orthographic = true;
            camera.orthographicSize = size.y * 1.05f;
            camera.aspect = aspect;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 50f;

            // The avatar faces +Z, so the preview camera sits in front of it.
            var distance = Mathf.Max(size.z * 2f, 2f);
            cameraObject.transform.position = center + new Vector3(0f, 0f, distance);
            cameraObject.transform.LookAt(center);
            Debug.Log(
                $"[Avatar] ortho preview: center={center} halfHeight={camera.orthographicSize:F2} "
                    + $"aspect={camera.aspect:F2} headViewport={camera.WorldToViewportPoint(new Vector3(0f, headY, 0f))}"
            );
            Debug.Log(
                $"[Avatar] preview camera center={center} size={size} distance={distance:F2}"
            );

            var key = new GameObject("KeyLight").AddComponent<Light>();
            key.type = LightType.Directional;
            key.intensity = 1.5f;
            key.transform.rotation = Quaternion.Euler(25f, 160f, 0f);

            var fill = new GameObject("FillLight").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.6f;
            fill.color = new Color(0.8f, 0.85f, 1f);
            fill.transform.rotation = Quaternion.Euler(10f, 20f, 0f);

            // The VRM ships emissive maps that blow the preview out (and wash the base colours),
            // so switch emission off for the render and restore it afterwards.
            var emissionStates = new System.Collections.Generic.List<(Material mat, Color color)>();
            foreach (var renderer in instance.GetComponentsInChildren<Renderer>())
            {
                foreach (var mat in renderer.sharedMaterials)
                {
                    if (mat != null && mat.HasProperty("_EmissionColor"))
                    {
                        emissionStates.Add((mat, mat.GetColor("_EmissionColor")));
                        mat.SetColor("_EmissionColor", Color.black);
                    }
                }
            }

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.3f, 0.31f, 0.36f);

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

            foreach (var (mat, color) in emissionStates)
            {
                mat.SetColor("_EmissionColor", color);
            }
            Debug.Log($"[Avatar] preview written: {PreviewPath} size={bounds.size}");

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














