using System;
using System.Collections.Generic;
using System.Linq;
using MCPForUnity.Editor.Helpers;
using MCPForUnity.Runtime.Bridges;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MCPForUnity.Editor.Tools
{
    /// <summary>
    /// Discovers and routes semantic runtime bridges from live Play Mode objects.
    /// Projects implement IMcpForUnityRuntimeBridge on runtime objects and expose only
    /// stable actions, fixtures, and state snapshots through this tool.
    /// </summary>
    [McpForUnityTool("manage_runtime_bridge", Description = "List runtime bridges or call their standard actions. Supports list, get_state, invoke_action, and apply_fixture during Play Mode.")]
    public static class ManageRuntimeBridge
    {
        public sealed class Parameters
        {
            [ToolParameter("Management action. Supported values: list, get_state, invoke_action, apply_fixture.", Required = false, DefaultValue = "list")]
            public string Action { get; set; }

            [ToolParameter("Bridge name used by get_state, invoke_action, or apply_fixture.", Required = false)]
            public string Bridge { get; set; }

            [ToolParameter("Optional bridge instance id to disambiguate multiple live instances with the same bridge name.", Required = false)]
            public int? InstanceId { get; set; }

            [ToolParameter("Bridge action name used by invoke_action.", Required = false)]
            public string BridgeAction { get; set; }

            [ToolParameter("Fixture name used by apply_fixture.", Required = false)]
            public string Fixture { get; set; }

            [ToolParameter("Arguments object forwarded to invoke_action or apply_fixture.", Required = false)]
            public object Args { get; set; }
        }

        public static object HandleCommand(JObject @params)
        {
            string action = GetString(@params, "action", "Action");
            action = string.IsNullOrWhiteSpace(action) ? "list" : action.Trim().ToLowerInvariant();

            switch (action)
            {
                case "list":
                    return ListBridges();
                case "get_state":
                    return GetState(@params);
                case "invoke":
                case "invoke_action":
                    return InvokeAction(@params);
                case "apply_fixture":
                    return ApplyFixture(@params);
                default:
                    return new ErrorResponse(
                        "invalid args",
                        new
                        {
                            reason = "Unknown manage_runtime_bridge action.",
                            supportedActions = new[] { "list", "get_state", "invoke_action", "apply_fixture" }
                        });
            }
        }

        private static object ListBridges()
        {
            if (!EditorApplication.isPlaying)
            {
                return new SuccessResponse(
                    "Runtime bridge discovery is available in Play Mode.",
                    new
                    {
                        isPlaying = false,
                        activeScene = SceneManager.GetActiveScene().name,
                        bridgeCount = 0,
                        bridges = Array.Empty<object>()
                    });
            }

            BridgeHandle[] handles = DiscoverBridgeHandles().ToArray();
            object[] bridges = handles.Select(BuildBridgeListItem).ToArray();

            return new SuccessResponse(
                "Discovered runtime bridges.",
                new
                {
                    isPlaying = true,
                    activeScene = SceneManager.GetActiveScene().name,
                    bridgeCount = bridges.Length,
                    bridges
                });
        }

        private static object GetState(JObject @params)
        {
            if (!EditorApplication.isPlaying)
            {
                return BuildNotInPlayModeError();
            }

            object resolution = TryResolveBridge(@params, out BridgeHandle handle, out RuntimeBridgeDescription description);
            if (resolution != null)
            {
                return resolution;
            }

            try
            {
                object result = handle.Bridge.GetState();
                return WrapBridgeStateResult(handle, description, result);
            }
            catch (Exception ex)
            {
                return new ErrorResponse(
                    "invalid args",
                    new
                    {
                        reason = "Bridge get_state threw an exception.",
                        bridge = BuildBridgeReference(handle),
                        exception = ex.Message
                    });
            }
        }

        private static object InvokeAction(JObject @params)
        {
            if (!EditorApplication.isPlaying)
            {
                return BuildNotInPlayModeError();
            }

            object resolution = TryResolveBridge(@params, out BridgeHandle handle, out RuntimeBridgeDescription description);
            if (resolution != null)
            {
                return resolution;
            }

            string bridgeAction = GetString(@params, "bridgeAction", "bridge_action", "actionName", "action_name");
            if (string.IsNullOrWhiteSpace(bridgeAction))
            {
                return new ErrorResponse(
                    "invalid args",
                    new
                    {
                        reason = "invoke_action requires a bridgeAction.",
                        bridge = BuildBridgeReference(handle)
                    });
            }

            if (!IsKnownAction(description, bridgeAction))
            {
                return new ErrorResponse(
                    "unknown action",
                    new
                    {
                        bridge = BuildBridgeReference(handle),
                        bridgeAction,
                        knownActions = GetKnownActionNames(description)
                    });
            }

            JObject args = GetArgsObject(@params);
            JObject payload = new JObject
            {
                ["action"] = bridgeAction,
                ["args"] = args
            };

            try
            {
                object result = handle.Bridge.InvokeAction(payload);
                return WrapBridgeOperationResult(handle, description, "Executed runtime bridge action.", result);
            }
            catch (Exception ex)
            {
                return new ErrorResponse(
                    "invalid args",
                    new
                    {
                        reason = "Bridge invoke_action threw an exception.",
                        bridge = BuildBridgeReference(handle),
                        bridgeAction,
                        exception = ex.Message
                    });
            }
        }

        private static object ApplyFixture(JObject @params)
        {
            if (!EditorApplication.isPlaying)
            {
                return BuildNotInPlayModeError();
            }

            object resolution = TryResolveBridge(@params, out BridgeHandle handle, out RuntimeBridgeDescription description);
            if (resolution != null)
            {
                return resolution;
            }

            string fixture = GetString(@params, "fixture", "fixtureName", "fixture_name", "Fixture");
            if (string.IsNullOrWhiteSpace(fixture))
            {
                return new ErrorResponse(
                    "invalid args",
                    new
                    {
                        reason = "apply_fixture requires a fixture name.",
                        bridge = BuildBridgeReference(handle)
                    });
            }

            if (!IsKnownFixture(description, fixture))
            {
                return new ErrorResponse(
                    "unknown fixture",
                    new
                    {
                        bridge = BuildBridgeReference(handle),
                        fixture,
                        knownFixtures = GetKnownFixtureNames(description)
                    });
            }

            JObject args = GetArgsObject(@params);
            JObject payload = new JObject
            {
                ["fixture"] = fixture,
                ["args"] = args
            };

            try
            {
                object result = handle.Bridge.ApplyFixture(payload);
                return WrapBridgeOperationResult(handle, description, "Applied runtime bridge fixture.", result);
            }
            catch (Exception ex)
            {
                return new ErrorResponse(
                    "invalid args",
                    new
                    {
                        reason = "Bridge apply_fixture threw an exception.",
                        bridge = BuildBridgeReference(handle),
                        fixture,
                        exception = ex.Message
                    });
            }
        }

        private static object TryResolveBridge(JObject @params, out BridgeHandle handle, out RuntimeBridgeDescription description)
        {
            handle = default;
            description = null;

            string bridgeName = GetString(@params, "bridge", "Bridge", "name", "Name");
            if (string.IsNullOrWhiteSpace(bridgeName))
            {
                return new ErrorResponse(
                    "invalid args",
                    new
                    {
                        reason = "Bridge name is required."
                    });
            }

            int requestedInstanceId = GetInt(@params, int.MinValue, "instanceId", "instance_id", "InstanceId");

            List<BridgeHandle> matches = DiscoverBridgeHandles()
                .Where(candidate => string.Equals(candidate.Bridge.BridgeName, bridgeName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (requestedInstanceId != int.MinValue)
            {
                matches = matches.Where(candidate => candidate.InstanceId == requestedInstanceId).ToList();
            }

            if (matches.Count == 0)
            {
                return new ErrorResponse(
                    "bridge not found",
                    new
                    {
                        bridge = bridgeName,
                        instanceId = requestedInstanceId == int.MinValue ? (int?)null : requestedInstanceId
                    });
            }

            if (matches.Count > 1)
            {
                return new ErrorResponse(
                    "ambiguous bridge",
                    new
                    {
                        bridge = bridgeName,
                        matches = matches.Select(candidate => BuildBridgeReference(candidate)).ToArray()
                    });
            }

            handle = matches[0];
            object describeResult = TryDescribe(handle, out description);
            if (describeResult != null)
            {
                return describeResult;
            }

            return null;
        }

        private static object BuildBridgeListItem(BridgeHandle handle)
        {
            object describeResult = TryDescribe(handle, out RuntimeBridgeDescription description);
            if (describeResult is ErrorResponse error)
            {
                return new
                {
                    name = string.IsNullOrWhiteSpace(handle.Bridge.BridgeName) ? handle.DisplayName : handle.Bridge.BridgeName,
                    description = handle.Bridge.BridgeDescription ?? string.Empty,
                    instanceId = handle.InstanceId,
                    sourceType = handle.SourceType,
                    objectName = handle.DisplayName,
                    hierarchyPath = handle.HierarchyPath,
                    scene = handle.SceneName,
                    isActive = handle.IsActive,
                    descriptorError = error.Error,
                    descriptorErrorData = error.Data
                };
            }

            return BuildBridgeDescriptor(handle, description);
        }

        private static object TryDescribe(BridgeHandle handle, out RuntimeBridgeDescription description)
        {
            description = null;

            try
            {
                description = handle.Bridge.Describe();
            }
            catch (Exception ex)
            {
                return new ErrorResponse(
                    "invalid args",
                    new
                    {
                        reason = "Bridge describe threw an exception.",
                        bridge = BuildBridgeReference(handle),
                        exception = ex.Message
                    });
            }

            if (description == null)
            {
                return new ErrorResponse(
                    "invalid args",
                    new
                    {
                        reason = "Bridge describe returned null.",
                        bridge = BuildBridgeReference(handle)
                    });
            }

            if (string.IsNullOrWhiteSpace(description.BridgeName))
            {
                description.BridgeName = handle.Bridge.BridgeName ?? handle.DisplayName;
            }

            if (string.IsNullOrWhiteSpace(description.BridgeDescription))
            {
                description.BridgeDescription = handle.Bridge.BridgeDescription ?? string.Empty;
            }

            description.Actions = description.Actions ?? Array.Empty<RuntimeBridgeActionDescriptor>();
            description.Fixtures = description.Fixtures ?? Array.Empty<RuntimeBridgeFixtureDescriptor>();
            return null;
        }

        private static object WrapBridgeStateResult(
            BridgeHandle handle,
            RuntimeBridgeDescription description,
            object result)
        {
            object bridgeDescriptor = BuildBridgeDescriptor(handle, description);

            if (result is ErrorResponse error)
            {
                return new ErrorResponse(
                    error.Error,
                    new
                    {
                        bridge = BuildBridgeReference(handle),
                        details = error.Data
                    });
            }

            if (result is PendingResponse pending)
            {
                return new PendingResponse(
                    pending.Message,
                    pending.PollIntervalSeconds,
                    new
                    {
                        bridge = bridgeDescriptor,
                        state = pending.Data
                    });
            }

            if (result is SuccessResponse success)
            {
                return new SuccessResponse(
                    string.IsNullOrWhiteSpace(success.Message) ? "Retrieved runtime bridge state." : success.Message,
                    new
                    {
                        bridge = bridgeDescriptor,
                        state = success.Data
                    });
            }

            return new SuccessResponse(
                "Retrieved runtime bridge state.",
                new
                {
                    bridge = bridgeDescriptor,
                    state = result
                });
        }

        private static object WrapBridgeOperationResult(
            BridgeHandle handle,
            RuntimeBridgeDescription description,
            string successMessage,
            object result)
        {
            object bridgeDescriptor = BuildBridgeDescriptor(handle, description);

            if (result is ErrorResponse error)
            {
                return new ErrorResponse(
                    error.Error,
                    new
                    {
                        bridge = BuildBridgeReference(handle),
                        details = error.Data
                    });
            }

            if (result is PendingResponse pending)
            {
                return new PendingResponse(
                    pending.Message,
                    pending.PollIntervalSeconds,
                    new
                    {
                        bridge = bridgeDescriptor,
                        result = pending.Data
                    });
            }

            if (result is SuccessResponse success)
            {
                return new SuccessResponse(
                    string.IsNullOrWhiteSpace(success.Message) ? successMessage : success.Message,
                    new
                    {
                        bridge = bridgeDescriptor,
                        result = success.Data
                    });
            }

            return new SuccessResponse(
                successMessage,
                new
                {
                    bridge = bridgeDescriptor,
                    result
                });
        }

        private static object BuildBridgeDescriptor(BridgeHandle handle, RuntimeBridgeDescription description)
        {
            RuntimeBridgeDescription safeDescription = description ?? new RuntimeBridgeDescription(
                handle.Bridge.BridgeName,
                handle.Bridge.BridgeDescription);

            return new
            {
                name = string.IsNullOrWhiteSpace(safeDescription.BridgeName) ? handle.DisplayName : safeDescription.BridgeName,
                description = safeDescription.BridgeDescription ?? string.Empty,
                instanceId = handle.InstanceId,
                sourceType = handle.SourceType,
                objectName = handle.DisplayName,
                hierarchyPath = handle.HierarchyPath,
                scene = handle.SceneName,
                isActive = handle.IsActive,
                descriptor = new
                {
                    bridgeName = safeDescription.BridgeName ?? string.Empty,
                    bridgeDescription = safeDescription.BridgeDescription ?? string.Empty,
                    actions = safeDescription.Actions ?? Array.Empty<RuntimeBridgeActionDescriptor>(),
                    fixtures = safeDescription.Fixtures ?? Array.Empty<RuntimeBridgeFixtureDescriptor>(),
                    metadata = safeDescription.Metadata
                }
            };
        }

        private static object BuildBridgeReference(BridgeHandle handle)
        {
            return new
            {
                name = string.IsNullOrWhiteSpace(handle.Bridge.BridgeName) ? handle.DisplayName : handle.Bridge.BridgeName,
                instanceId = handle.InstanceId,
                sourceType = handle.SourceType,
                objectName = handle.DisplayName,
                hierarchyPath = handle.HierarchyPath,
                scene = handle.SceneName
            };
        }

        private static bool IsKnownAction(RuntimeBridgeDescription description, string bridgeAction)
        {
            RuntimeBridgeActionDescriptor[] actions = description != null && description.Actions != null
                ? description.Actions
                : Array.Empty<RuntimeBridgeActionDescriptor>();
            return actions.Any(action => !string.IsNullOrWhiteSpace(action.Name)
                && string.Equals(action.Name, bridgeAction, StringComparison.OrdinalIgnoreCase));
        }

        private static bool IsKnownFixture(RuntimeBridgeDescription description, string fixture)
        {
            RuntimeBridgeFixtureDescriptor[] fixtures = description != null && description.Fixtures != null
                ? description.Fixtures
                : Array.Empty<RuntimeBridgeFixtureDescriptor>();
            return fixtures.Any(item => !string.IsNullOrWhiteSpace(item.Name)
                && string.Equals(item.Name, fixture, StringComparison.OrdinalIgnoreCase));
        }

        private static string[] GetKnownActionNames(RuntimeBridgeDescription description)
        {
            return description != null && description.Actions != null
                ? description.Actions
                    .Where(action => !string.IsNullOrWhiteSpace(action.Name))
                    .Select(action => action.Name)
                    .ToArray()
                : Array.Empty<string>();
        }

        private static string[] GetKnownFixtureNames(RuntimeBridgeDescription description)
        {
            return description != null && description.Fixtures != null
                ? description.Fixtures
                    .Where(fixture => !string.IsNullOrWhiteSpace(fixture.Name))
                    .Select(fixture => fixture.Name)
                    .ToArray()
                : Array.Empty<string>();
        }

        private static IEnumerable<BridgeHandle> DiscoverBridgeHandles()
        {
            foreach (BridgeHandle handle in DiscoverFromComponents())
            {
                yield return handle;
            }

            foreach (BridgeHandle handle in DiscoverFromScriptableObjects())
            {
                yield return handle;
            }
        }

        private static IEnumerable<BridgeHandle> DiscoverFromComponents()
        {
            MonoBehaviour[] behaviours = UnityEngine.Resources.FindObjectsOfTypeAll<MonoBehaviour>();
            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour behaviour = behaviours[i];
                if (behaviour == null || EditorUtility.IsPersistent(behaviour))
                {
                    continue;
                }

                if (!(behaviour is IMcpForUnityRuntimeBridge bridge))
                {
                    continue;
                }

                if (!behaviour.gameObject.scene.IsValid())
                {
                    continue;
                }

                yield return new BridgeHandle(
                    bridge,
                    behaviour.GetInstanceID(),
                    behaviour.GetType().FullName,
                    behaviour.gameObject.scene.name,
                    GetHierarchyPath(behaviour.transform),
                    behaviour.isActiveAndEnabled,
                    behaviour.gameObject.name);
            }
        }

        private static IEnumerable<BridgeHandle> DiscoverFromScriptableObjects()
        {
            ScriptableObject[] assets = UnityEngine.Resources.FindObjectsOfTypeAll<ScriptableObject>();
            for (int i = 0; i < assets.Length; i++)
            {
                ScriptableObject asset = assets[i];
                if (asset == null || EditorUtility.IsPersistent(asset))
                {
                    continue;
                }

                if (!(asset is IMcpForUnityRuntimeBridge bridge))
                {
                    continue;
                }

                yield return new BridgeHandle(
                    bridge,
                    asset.GetInstanceID(),
                    asset.GetType().FullName,
                    string.Empty,
                    asset.name,
                    true,
                    asset.name);
            }
        }

        private static ErrorResponse BuildNotInPlayModeError()
        {
            return new ErrorResponse(
                "not in play mode",
                new
                {
                    activeScene = SceneManager.GetActiveScene().name
                });
        }

        private static JObject GetArgsObject(JObject @params)
        {
            JToken token = GetToken(@params, "args", "Args", "payload", "Payload", "parameters", "Parameters");
            if (token is JObject objectToken)
            {
                return objectToken;
            }

            return new JObject();
        }

        private static string GetString(JObject @params, params string[] names)
        {
            return ParamCoercion.CoerceString(GetToken(@params, names), null);
        }

        private static int GetInt(JObject @params, int defaultValue, params string[] names)
        {
            return ParamCoercion.CoerceInt(GetToken(@params, names), defaultValue);
        }

        private static JToken GetToken(JObject @params, params string[] names)
        {
            if (@params == null || names == null)
            {
                return null;
            }

            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i];
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                JToken token = @params[name];
                if (token != null)
                {
                    return token;
                }
            }

            return null;
        }

        private static string GetHierarchyPath(Transform transform)
        {
            if (transform == null)
            {
                return string.Empty;
            }

            List<string> segments = new List<string>();
            Transform current = transform;
            while (current != null)
            {
                segments.Add(current.name);
                current = current.parent;
            }

            segments.Reverse();
            return string.Join("/", segments);
        }

        private readonly struct BridgeHandle
        {
            public BridgeHandle(
                IMcpForUnityRuntimeBridge bridge,
                int instanceId,
                string sourceType,
                string sceneName,
                string hierarchyPath,
                bool isActive,
                string displayName)
            {
                Bridge = bridge;
                InstanceId = instanceId;
                SourceType = sourceType ?? string.Empty;
                SceneName = sceneName ?? string.Empty;
                HierarchyPath = hierarchyPath ?? string.Empty;
                IsActive = isActive;
                DisplayName = displayName ?? string.Empty;
            }

            public IMcpForUnityRuntimeBridge Bridge { get; }

            public int InstanceId { get; }

            public string SourceType { get; }

            public string SceneName { get; }

            public string HierarchyPath { get; }

            public bool IsActive { get; }

            public string DisplayName { get; }
        }
    }
}
