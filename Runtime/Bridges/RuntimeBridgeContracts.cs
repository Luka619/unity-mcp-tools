using System;

namespace MCPForUnity.Runtime.Bridges
{
    [Serializable]
    public sealed class RuntimeBridgeDescription
    {
        public string BridgeName;
        public string BridgeDescription;
        public RuntimeBridgeActionDescriptor[] Actions = Array.Empty<RuntimeBridgeActionDescriptor>();
        public RuntimeBridgeFixtureDescriptor[] Fixtures = Array.Empty<RuntimeBridgeFixtureDescriptor>();
        public object Metadata;

        public RuntimeBridgeDescription()
        {
        }

        public RuntimeBridgeDescription(
            string bridgeName,
            string bridgeDescription,
            RuntimeBridgeActionDescriptor[] actions = null,
            RuntimeBridgeFixtureDescriptor[] fixtures = null,
            object metadata = null)
        {
            BridgeName = bridgeName ?? string.Empty;
            BridgeDescription = bridgeDescription ?? string.Empty;
            Actions = actions ?? Array.Empty<RuntimeBridgeActionDescriptor>();
            Fixtures = fixtures ?? Array.Empty<RuntimeBridgeFixtureDescriptor>();
            Metadata = metadata;
        }
    }

    [Serializable]
    public sealed class RuntimeBridgeActionDescriptor
    {
        public string Name;
        public string Description;
        public RuntimeBridgeParameterDescriptor[] Parameters = Array.Empty<RuntimeBridgeParameterDescriptor>();

        public RuntimeBridgeActionDescriptor()
        {
        }

        public RuntimeBridgeActionDescriptor(
            string name,
            string description,
            RuntimeBridgeParameterDescriptor[] parameters = null)
        {
            Name = name ?? string.Empty;
            Description = description ?? string.Empty;
            Parameters = parameters ?? Array.Empty<RuntimeBridgeParameterDescriptor>();
        }
    }

    [Serializable]
    public sealed class RuntimeBridgeFixtureDescriptor
    {
        public string Name;
        public string Description;
        public RuntimeBridgeParameterDescriptor[] Parameters = Array.Empty<RuntimeBridgeParameterDescriptor>();

        public RuntimeBridgeFixtureDescriptor()
        {
        }

        public RuntimeBridgeFixtureDescriptor(
            string name,
            string description,
            RuntimeBridgeParameterDescriptor[] parameters = null)
        {
            Name = name ?? string.Empty;
            Description = description ?? string.Empty;
            Parameters = parameters ?? Array.Empty<RuntimeBridgeParameterDescriptor>();
        }
    }

    [Serializable]
    public sealed class RuntimeBridgeParameterDescriptor
    {
        public string Name;
        public string Description;
        public string Type = "string";
        public bool Required = true;
        public string DefaultValue;

        public RuntimeBridgeParameterDescriptor()
        {
        }

        public RuntimeBridgeParameterDescriptor(
            string name,
            string description,
            string type = "string",
            bool required = true,
            string defaultValue = null)
        {
            Name = name ?? string.Empty;
            Description = description ?? string.Empty;
            Type = string.IsNullOrWhiteSpace(type) ? "string" : type;
            Required = required;
            DefaultValue = defaultValue;
        }
    }
}
