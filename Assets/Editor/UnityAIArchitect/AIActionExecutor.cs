using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;

namespace UnityAIArchitect
{
    /// <summary>
    /// Validates and executes typed AICommands inside a single collapsible Unity Undo group.
    /// </summary>
    [NoAutoStaticsCleanup]
    public static class AIActionExecutor
    {
        private static readonly HashSet<string> AllowedPrimitives = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Cube", "Sphere", "Plane", "Cylinder", "Capsule"
        };

        /// <summary>
        /// Performs a dry-run validation pass over the plan without mutating the scene.
        /// </summary>
        public static ValidationReport ValidatePlan(AIActionPlan plan)
        {
            var report = new ValidationReport();

            if (plan == null || plan.commands == null || plan.commands.Count == 0)
            {
                report.errors.Add("Plan is empty or failed to parse.");
                return report;
            }

            var plannedNames = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < plan.commands.Count; i++)
            {
                var cmd = plan.commands[i];
                if (string.IsNullOrWhiteSpace(cmd.type))
                {
                    report.errors.Add($"Command [{i}] is missing 'type'.");
                    continue;
                }

                switch (cmd.type)
                {
                    case "create_primitive":
                        if (string.IsNullOrWhiteSpace(cmd.name))
                            report.warnings.Add($"Command [{i}] create_primitive has no name; a default will be used.");
                        else
                            plannedNames.Add(cmd.name);

                        if (!AllowedPrimitives.Contains(cmd.primitiveType ?? ""))
                            report.errors.Add($"Command [{i}] invalid primitiveType '{cmd.primitiveType}'.");

                        if (!string.IsNullOrWhiteSpace(cmd.colorHex) && !ColorUtility.TryParseHtmlString(cmd.colorHex, out _))
                            report.warnings.Add($"Command [{i}] invalid colorHex '{cmd.colorHex}'; default material will be used.");
                        break;

                    case "add_component":
                        if (string.IsNullOrWhiteSpace(cmd.targetName))
                            report.errors.Add($"Command [{i}] add_component is missing 'targetName'.");
                        else if (!plannedNames.Contains(cmd.targetName) && GameObject.Find(cmd.targetName) == null)
                            report.warnings.Add($"Command [{i}] target '{cmd.targetName}' not yet in scene or earlier in plan.");

                        if (string.IsNullOrWhiteSpace(cmd.componentType))
                            report.errors.Add($"Command [{i}] add_component is missing 'componentType'.");
                        break;

                    case "set_transform":
                        if (string.IsNullOrWhiteSpace(cmd.targetName))
                            report.errors.Add($"Command [{i}] set_transform is missing 'targetName'.");
                        break;

                    case "create_script":
                        if (string.IsNullOrWhiteSpace(cmd.scriptName) || string.IsNullOrWhiteSpace(cmd.code))
                            report.errors.Add($"Command [{i}] create_script requires both 'scriptName' and 'code'.");
                        else if (cmd.code.Contains("System.IO") || cmd.code.Contains("UnityEditor"))
                            report.errors.Add($"Command [{i}] create_script '{cmd.scriptName}' blocked: forbidden namespace (System.IO / UnityEditor).");
                        else if (!cmd.code.Contains("MonoBehaviour"))
                            report.errors.Add($"Command [{i}] create_script '{cmd.scriptName}' must inherit from MonoBehaviour.");
                        break;

                    case "attach_script":
                        if (string.IsNullOrWhiteSpace(cmd.targetName) || string.IsNullOrWhiteSpace(cmd.scriptName))
                            report.errors.Add($"Command [{i}] attach_script requires 'targetName' and 'scriptName'.");
                        break;

                    default:
                        report.warnings.Add($"Command [{i}] unknown command type '{cmd.type}' will be skipped.");
                        break;
                }
            }

            return report;
        }

        /// <summary>
        /// Applies all validated commands under a timestamped parent inside one Undo group.
        /// Returns the number of commands successfully executed.
        /// </summary>
        public static int ExecutePlan(AIActionPlan plan, out List<string> logs)
        {
            logs = new List<string>();
            int executed = 0;

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("AI Architect Apply Plan");
            int undoGroup = Undo.GetCurrentGroup();

            string rootName = $"AI_Generated_{DateTime.Now:yyyyMMdd_HHmmss}";
            var rootObj = new GameObject(rootName);
            Undo.RegisterCreatedObjectUndo(rootObj, "Create AI Root");

            var createdMap = new Dictionary<string, GameObject>(StringComparer.Ordinal);

            foreach (var cmd in plan.commands)
            {
                try
                {
                    switch (cmd.type)
                    {
                        case "create_primitive":
                            var pType = (PrimitiveType)Enum.Parse(typeof(PrimitiveType), cmd.primitiveType, true);
                            var go = GameObject.CreatePrimitive(pType);
                            go.name = string.IsNullOrWhiteSpace(cmd.name) ? $"{cmd.primitiveType}_{executed}" : cmd.name;
                            go.transform.SetParent(rootObj.transform);
                            go.transform.position = cmd.GetPosition();
                            go.transform.eulerAngles = cmd.GetRotation();
                            go.transform.localScale = cmd.GetScale();

                            if (!string.IsNullOrWhiteSpace(cmd.colorHex) && ColorUtility.TryParseHtmlString(cmd.colorHex, out Color color))
                            {
                                var renderer = go.GetComponent<Renderer>();
                                if (renderer != null)
                                {
                                    var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                                    var mat = new Material(shader) { color = color };
                                    renderer.sharedMaterial = mat;
                                }
                            }

                            Undo.RegisterCreatedObjectUndo(go, $"Create {go.name}");
                            createdMap[go.name] = go;
                            logs.Add($"[OK] Created {cmd.primitiveType} '{go.name}'.");
                            executed++;
                            break;

                        case "add_component":
                            var target = ResolveTarget(cmd.targetName, createdMap);
                            if (target == null)
                            {
                                logs.Add($"[SKIP] Target '{cmd.targetName}' not found.");
                                continue;
                            }
                            Type compType = ResolveComponentType(cmd.componentType);
                            if (compType == null)
                            {
                                logs.Add($"[SKIP] Component type '{cmd.componentType}' could not be resolved.");
                                continue;
                            }
                            Undo.AddComponent(target, compType);
                            logs.Add($"[OK] Added {compType.Name} to '{target.name}'.");
                            executed++;
                            break;

                        case "set_transform":
                            var tfTarget = ResolveTarget(cmd.targetName, createdMap);
                            if (tfTarget == null)
                            {
                                logs.Add($"[SKIP] Target '{cmd.targetName}' not found.");
                                continue;
                            }
                            Undo.RecordObject(tfTarget.transform, $"Set Transform {tfTarget.name}");
                            if (cmd.position != null && cmd.position.Length >= 3) tfTarget.transform.position = cmd.GetPosition();
                            if (cmd.rotation != null && cmd.rotation.Length >= 3) tfTarget.transform.eulerAngles = cmd.GetRotation();
                            if (cmd.scale != null && cmd.scale.Length >= 3) tfTarget.transform.localScale = cmd.GetScale();
                            logs.Add($"[OK] Updated transform on '{tfTarget.name}'.");
                            executed++;
                            break;

                        case "create_script":
                        case "attach_script":
                            logs.Add($"[INFO] '{cmd.type}' queued for Pass 3 (domain-reload handler).");
                            break;
                    }
                }
                catch (Exception ex)
                {
                    logs.Add($"[ERROR] Failed executing '{cmd.type}': {ex.Message}");
                }
            }

            Undo.CollapseUndoOperations(undoGroup);
            Selection.activeGameObject = rootObj;
            return executed;
        }

        private static GameObject ResolveTarget(string name, Dictionary<string, GameObject> createdMap)
        {
            if (createdMap.TryGetValue(name, out var obj)) return obj;
            return GameObject.Find(name);
        }

        private static Type ResolveComponentType(string typeName)
        {
            var candidates = new[]
            {
                $"UnityEngine.{typeName}, UnityEngine.PhysicsModule",
                $"UnityEngine.{typeName}, UnityEngine.CoreModule",
                $"UnityEngine.{typeName}, UnityEngine.AudioModule",
                $"UnityEngine.{typeName}, UnityEngine"
            };

            foreach (var c in candidates)
            {
                var t = Type.GetType(c, false, true);
                if (t != null && typeof(Component).IsAssignableFrom(t)) return t;
            }
            return null;
        }
    }
}