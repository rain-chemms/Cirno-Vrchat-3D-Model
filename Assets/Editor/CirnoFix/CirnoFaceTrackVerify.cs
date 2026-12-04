using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using VRC.SDK3.Avatars.Components;

namespace XWearBatchExport
{
    /// <summary>
    /// Read-only check of the configured face tracking: runs the SDK's own mapping validator
    /// (the same one the Build panel uses) and prints every issue it reports.
    /// </summary>
    public static class CirnoFaceTrackVerify
    {
        private const string ScenePath = "Assets/Scenes/CirnoAvatar.unity";

        public static void Run()
        {
            try
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                var descriptor = UnityEngine.Object
                    .FindObjectsByType<VRCAvatarDescriptor>(FindObjectsSortMode.None)
                    .First();
                Debug.Log(
                    $"[FTVerify] enableFaceTracking={descriptor.enableFaceTracking} "
                        + $"useAllTrackingKeys={descriptor.useAllTrackingKeys} lipSync={descriptor.lipSync} "
                        + $"meshes={descriptor.faceTrackingMeshes.Count} sets={descriptor.faceTrackingBlendshapesSetList.Count} "
                        + $"behaviors={descriptor.faceTrackingParameterBehaviors.Count}"
                );

                foreach (var set in descriptor.faceTrackingBlendshapesSetList)
                {
                    var visemes = set.visemeBlendshapeNames.Count(n => !string.IsNullOrEmpty(n));
                    var keys = set.faceTrackingBlendshapeNames.Count(n => !string.IsNullOrEmpty(n));
                    Debug.Log($"[FTVerify] set '{set.setName}' weight={set.setWeight} visemes={visemes} trackingKeys={keys}");
                }

                var validator = AppDomain.CurrentDomain
                    .GetAssemblies()
                    .SelectMany(SafeTypes)
                    .FirstOrDefault(t => t != null && t.Name == "FaceTrackingMappingValidator");
                if (validator == null)
                {
                    Debug.Log("[FTVerify] FaceTrackingMappingValidator not found (skipping SDK check)");
                    EditorApplication.Exit(0);
                    return;
                }

                var method = validator.GetMethod("CollectIssues", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                if (method == null)
                {
                    Debug.Log("[FTVerify] CollectIssues not found (skipping SDK check)");
                    EditorApplication.Exit(0);
                    return;
                }

                var issues = method.Invoke(null, new object[] { descriptor });
                var any = false;
                foreach (var field in issues.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    var value = field.GetValue(issues);
                    var values = value as IEnumerable;
                    if (values != null && !(value is string))
                    {
                        foreach (var item in values)
                        {
                            any = true;
                            Debug.Log($"[FTVerify] {field.Name}: {item}");
                        }

                        continue;
                    }

                    if (value is bool b && b)
                    {
                        any = true;
                        Debug.Log($"[FTVerify] {field.Name}: true");
                    }
                }

                Debug.Log($"[FTVerify] SDK issues={(any ? "see above" : "none")}");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[FTVerify] FAILED: " + e);
                EditorApplication.Exit(1);
            }
        }

        private static IEnumerable<Type> SafeTypes(Assembly assembly)
        {
            try
            {
                return assembly.GetTypes();
            }
            catch
            {
                return Array.Empty<Type>();
            }
        }
    }
}
