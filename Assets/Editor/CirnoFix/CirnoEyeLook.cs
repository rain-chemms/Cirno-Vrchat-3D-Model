using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;

namespace XWearBatchExport
{
    /// <summary>
    /// VRChat blends eye rotation between "straight" and the four extreme poses, so scaling those
    /// extremes toward straight shrinks the eye swing without touching the rig.
    /// </summary>
    public static class CirnoEyeLook
    {
        [MenuItem("Tools/Cirno/Eye Look: 70% Amplitude + Rebuild")]
        public static void Amplitude70()
        {
            Apply(0.7f);
        }

        [MenuItem("Tools/Cirno/Eye Look: 50% Amplitude + Rebuild")]
        public static void Amplitude50()
        {
            Apply(0.5f);
        }

        [MenuItem("Tools/Cirno/Eye Look: 30% Amplitude + Rebuild")]
        public static void Amplitude30()
        {
            Apply(0.3f);
        }

        [MenuItem("Tools/Cirno/Eye Look: Report")]
        public static void Report()
        {
            var avatar = CirnoAvatarFixer.FindAvatar();
            if (avatar == null)
            {
                Debug.Log("[EyeLook] no avatar");
                return;
            }

            var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
            var so = new SerializedObject(descriptor);
            var straight = so.FindProperty("customEyeLookSettings.eyesLookingStraight");

            foreach (var pair in new[]
            {
                ("straight", "eyesLookingStraight"),
                ("up", "eyesLookingUp"),
                ("down", "eyesLookingDown"),
                ("left", "eyesLookingLeft"),
                ("right", "eyesLookingRight"),
            })
            {
                var property = so.FindProperty($"customEyeLookSettings.{pair.Item2}");
                if (property == null)
                {
                    continue;
                }

                var left = property.FindPropertyRelative("left")?.quaternionValue ?? Quaternion.identity;
                var right = property.FindPropertyRelative("right")?.quaternionValue ?? Quaternion.identity;
                var straightLeft = straight.FindPropertyRelative("left").quaternionValue;
                var straightRight = straight.FindPropertyRelative("right").quaternionValue;

                var deltaLeft = (Quaternion.Inverse(straightLeft) * left).eulerAngles;
                var deltaRight = (Quaternion.Inverse(straightRight) * right).eulerAngles;
                Debug.Log(
                    $"[EyeLook] {pair.Item1}: leftDelta={Normalize(deltaLeft)} rightDelta={Normalize(deltaRight)}"
                );
            }
        }

        private static Vector3 Normalize(Vector3 euler)
        {
            return new Vector3(
                Mathf.DeltaAngle(0f, euler.x),
                Mathf.DeltaAngle(0f, euler.y),
                Mathf.DeltaAngle(0f, euler.z)
            );
        }

        private static async void Apply(float factor)
        {
            try
            {
                var avatar = CirnoAvatarFixer.FindAvatar();
                if (avatar == null)
                {
                    EditorUtility.DisplayDialog("Cirno", "No avatar in the open scene.", "OK");
                    return;
                }

                var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
                var so = new SerializedObject(descriptor);
                var straight = so.FindProperty("customEyeLookSettings.eyesLookingStraight");
                var straightLeft = straight.FindPropertyRelative("left").quaternionValue;
                var straightRight = straight.FindPropertyRelative("right").quaternionValue;

                foreach (var name in new[]
                {
                    "eyesLookingUp",
                    "eyesLookingDown",
                    "eyesLookingLeft",
                    "eyesLookingRight",
                })
                {
                    var property = so.FindProperty($"customEyeLookSettings.{name}");
                    if (property == null)
                    {
                        continue;
                    }

                    foreach (var (side, straightRotation) in new[]
                    {
                        ("left", straightLeft),
                        ("right", straightRight),
                    })
                    {
                        var relative = property.FindPropertyRelative(side);
                        if (relative == null)
                        {
                            continue;
                        }

                        var delta = Quaternion.Inverse(straightRotation) * relative.quaternionValue;
                        relative.quaternionValue =
                            straightRotation * Quaternion.Slerp(Quaternion.identity, delta, factor);
                    }
                }

                so.ApplyModifiedPropertiesWithoutUndo();
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(avatar.scene);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(avatar.scene);
                Debug.Log($"[EyeLook] amplitude scaled to {factor:P0}, scene saved");

                EditorWindow.GetWindow<VRCSdkControlPanel>();
                if (VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder))
                {
                    builder.SelectAvatar(avatar);
                    await builder.BuildAndTest(avatar);
                    Debug.Log("[EyeLook] rebuilt");
                }
                else
                {
                    Debug.LogWarning("[EyeLook] values saved; press Build & Test in the SDK panel");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[EyeLook] FAILED: {e}");
            }
        }
    }
}
