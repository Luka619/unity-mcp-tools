using Newtonsoft.Json.Linq;

namespace MCPForUnity.Runtime.Bridges
{
    /// <summary>
    /// Runtime bridge contract for project-defined semantic controls.
    /// The package owns discovery and routing. Projects only implement this interface
    /// on live runtime objects when they want higher-level commands.
    /// </summary>
    public interface IMcpForUnityRuntimeBridge
    {
        string BridgeName { get; }

        string BridgeDescription { get; }

        RuntimeBridgeDescription Describe();

        object GetState();

        object InvokeAction(JObject @params);

        object ApplyFixture(JObject @params);
    }
}
