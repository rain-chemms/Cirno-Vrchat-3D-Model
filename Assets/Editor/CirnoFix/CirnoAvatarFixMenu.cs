using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using VRC.SDK3.Avatars.Components;

namespace XWearBatchExport
{
    /// <summary>Editor menu entry points for the Cirno avatar repair.</summary>
    public static class CirnoAvatarFixMenu
    {
        [MenuItem("Tools/Cirno/Fix Render Pipeline + MToon Materials")]
        public static void FixAll()
        {
            var avatar = CirnoAvatarFixer.FindAvatar();
            if (avatar == null)
            {
                EditorUtility.DisplayDialog(
                    "Cirno",
                    "No VRCAvatarDescriptor in the open scene. Open CirnoAvatar.unity first.",
                    "OK"
                );
                return;
            }

            try
            {
                CirnoAvatarFixer.ApplyAll(avatar);
                EditorUtility.DisplayDialog(
                    "Cirno",
                    "Done.\nProject switched to Built-in RP, materials converted to VRM10/MToon10.\n" +
                    "Reopen the VRChat SDK Build panel and press Build & Test.",
                    "OK"
                );
            }
            catch (Exception e)
            {
                Debug.LogError($"[CirnoFix] FAILED: {e}");
                EditorUtility.DisplayDialog("Cirno", $"Failed:\n{e.Message}", "OK");
            }
        }

        [MenuItem("Tools/Cirno/Resize Avatar (half) + View To Face")]
        public static void ResizeHalf()
        {
            var avatar = CirnoAvatarFixer.FindAvatar();
            if (avatar == null)
            {
                EditorUtility.DisplayDialog(
                    "Cirno",
                    "No VRCAvatarDescriptor in the open scene. Open CirnoAvatar.unity first.",
                    "OK"
                );
                return;
            }

            try
            {
                CirnoAvatarFixer.ApplyAll(avatar, 0.5f);
                var descriptor = avatar.GetComponent<VRC.SDK3.Avatars.Components.VRCAvatarDescriptor>();
                EditorUtility.DisplayDialog(
                    "Cirno",
                    $"Done.\n\nroot scale = {avatar.transform.localScale.x:F3}\n" +
                    $"ViewPosition = {descriptor.ViewPosition}\n\n" +
                    "Now press Build & Test in the VRChat SDK panel.",
                    "OK"
                );
            }
            catch (Exception e)
            {
                Debug.LogError($"[CirnoFix] FAILED: {e}");
                EditorUtility.DisplayDialog("Cirno", $"Failed:\n{e.Message}", "OK");
            }
        }

        [MenuItem("Tools/Cirno/Report Avatar Materials")]
        public static void Report()
        {
            var avatar = CirnoAvatarFixer.FindAvatar();
            Debug.Log(
                $"[CirnoFix] pipeline={(GraphicsSettings.defaultRenderPipeline == null ? "Built-in" : GraphicsSettings.defaultRenderPipeline.name)}"
            );

            if (avatar == null)
            {
                Debug.Log("[CirnoFix] no avatar found");
                return;
            }

            foreach (var renderer in avatar.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var material in renderer.sharedMaterials.Where(m => m != null))
                {
                    Debug.Log($"[CirnoFix] {renderer.name} -> {material.name} : {material.shader.name}");
                }
            }
        }
    }
}

