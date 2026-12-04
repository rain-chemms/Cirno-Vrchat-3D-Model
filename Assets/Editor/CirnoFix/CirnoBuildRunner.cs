using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;
using VRC.SDK3A.Editor;
using VRC.SDKBase.Editor;

namespace XWearBatchExport
{
    /// <summary>
    /// Batch entry point: repairs the avatar for VRChat (built-in pipeline, MToon materials,
    /// scale, view position) and then runs the SDK "Build &amp; Test" so the avatar is registered
    /// as a local test avatar.
    /// </summary>
    public static class CirnoBuildRunner
    {
        private const string ScenePath = "Assets/Scenes/CirnoAvatar.unity";

        public static void Run()
        {
            RunAsync();
        }

        private static async void RunAsync()
        {
            try
            {
                var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var avatar = CirnoAvatarFixer.FindAvatar();
                if (avatar == null)
                {
                    throw new Exception("no VRCAvatarDescriptor in the scene");
                }

                Debug.Log($"[Build] avatar='{avatar.name}'");
                var scaleArg = Environment
                    .GetCommandLineArgs()
                    .SkipWhile(a => a != "-heightScale")
                    .Skip(1)
                    .FirstOrDefault();
                var heightMultiplier = 1f;
                if (!string.IsNullOrEmpty(scaleArg))
                {
                    heightMultiplier = float.Parse(
                        scaleArg,
                        System.Globalization.CultureInfo.InvariantCulture
                    );
                }

                Debug.Log($"[Build] heightScale={heightMultiplier}");
                CirnoAvatarFixer.ApplyAll(avatar, heightMultiplier);

                var urpLeft = avatar
                    .GetComponentsInChildren<Renderer>(true)
                    .SelectMany(r => r.sharedMaterials)
                    .Where(m => m != null && m.shader.name.Contains("Universal Render Pipeline"))
                    .Select(m => m.name)
                    .Distinct()
                    .ToArray();
                if (urpLeft.Length > 0)
                {
                    throw new Exception($"URP materials still present: {string.Join(", ", urpLeft)}");
                }

                var animator = avatar.GetComponent<Animator>();
                var descriptor = avatar.GetComponent<VRCAvatarDescriptor>();
                Debug.Log(
                    $"[Build] precheck: isHuman={(animator.avatar != null && animator.avatar.isHuman)} "
                        + $"viewPos={descriptor.ViewPosition} eyeLook={descriptor.enableEyeLook} "
                        + $"rootScale={avatar.transform.lossyScale}"
                );

                EditorSceneManager.SaveScene(scene);
                AssetDatabase.SaveAssets();

                Debug.Log(
                    $"[Build] scale check: root={avatar.transform.localScale} "
                        + $"armature={(avatar.transform.Find("Root") == null ? "missing" : avatar.transform.Find("Root").localScale.ToString())}"
                );

                // The builder registry is populated by the SDK control panel, which does not exist
                // in batch mode until the window is created.
                var panel = EditorWindow.GetWindow<VRCSdkControlPanel>();
                if (panel == null)
                {
                    Debug.LogWarning("[Build] could not open the VRChat SDK panel");
                }

                if (VRCSdkControlPanel.TryGetBuilder<IVRCSdkAvatarBuilderApi>(out var builder))
                {
                    builder.SelectAvatar(avatar);
                    Debug.Log("[Build] Build & Test started (panel API)");
                    await builder.BuildAndTest(avatar);
                    Debug.Log("[Build] Build & Test finished");
                }
                else
                {
                    Debug.LogWarning("[Build] panel API unavailable, trying VRC_SdkBuilder directly");
                    var sdkBuilder = AppDomain
                        .CurrentDomain.GetAssemblies()
                        .SelectMany(a =>
                        {
                            try
                            {
                                return a.GetTypes();
                            }
                            catch
                            {
                                return Array.Empty<Type>();
                            }
                        })
                        .FirstOrDefault(t => t.Name == "VRC_SdkBuilder");
                    if (sdkBuilder == null)
                    {
                        throw new Exception("VRC_SdkBuilder type not found");
                    }

                    var exportAndTest = sdkBuilder.GetMethod(
                        "RunExportAndTestAvatarBlueprint",
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static
                    );
                    if (exportAndTest == null)
                    {
                        throw new Exception("RunExportAndTestAvatarBlueprint not found");
                    }

                    Debug.Log("[Build] Build & Test started (direct SDK call)");
                    exportAndTest.Invoke(null, new object[] { avatar });
                    Debug.Log("[Build] Build & Test finished");
                }

                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Build] FAILED: {e}");
                EditorApplication.Exit(1);
            }
        }
    }
}


