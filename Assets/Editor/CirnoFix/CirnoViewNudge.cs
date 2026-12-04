using System;
using UnityEditor;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;

namespace XWearBatchExport
{
    /// <summary>
    /// Nudges the avatar's ViewPosition by 5 cm and rebuilds, so the eye height can be dialled in
    /// from the editor in a couple of clicks.
    /// </summary>
    public static class CirnoViewNudge
    {
        [MenuItem("Tools/Cirno/View Up 5cm + Rebuild")]
        public static void Up()
        {
            Nudge(0.05f);
        }

        [MenuItem("Tools/Cirno/View Down 5cm + Rebuild")]
        public static void Down()
        {
            Nudge(-0.05f);
        }

        private static async void Nudge(float delta)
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
                var position = descriptor.ViewPosition;
                position.y += delta;
                descriptor.ViewPosition = position;
                EditorUtility.SetDirty(descriptor);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(avatar.scene);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(avatar.scene);

                Debug.Log($"[Nudge] ViewPosition={descriptor.ViewPosition}");

                EditorWindow.GetWindow<VRCSdkControlPanel>();
                if (VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder))
                {
                    builder.SelectAvatar(avatar);
                    await builder.BuildAndTest(avatar);
                    Debug.Log("[Nudge] rebuilt");
                }
                else
                {
                    Debug.LogWarning("[Nudge] builder unavailable, values saved; press Build & Test");
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[Nudge] FAILED: {e}");
            }
        }
    }
}
