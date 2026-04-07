# Runtime Bridge Authoring Guide

Use runtime bridges when an MCP client needs to control **game logic** in a stable, semantic way.

## When to implement a bridge
- Implement a bridge when your project needs commands like `load encounter`, `spawn test fixture`, `advance dialogue`, or `set camera state`.
- Do **not** implement a bridge for raw editor tasks. Use existing editor tools for scene, asset, component, or play mode control.
- Do **not** expose arbitrary field mutation or “run any method” helpers. Bridges should publish only stable, intentional commands.

## Contract
Implement [`IMcpForUnityRuntimeBridge`](./Runtime/Bridges/IMcpForUnityRuntimeBridge.cs) on a live Play Mode object.

Every bridge must provide:
- `BridgeName`: stable public name used by MCP clients.
- `BridgeDescription`: short description of the gameplay/system surface it controls.
- `Describe()`: returns a `RuntimeBridgeDescription` with:
  - declared `actions`
  - declared `fixtures`
  - optional `metadata`
- `GetState()`: returns a pure data snapshot for validation and acceptance.
- `InvokeAction(JObject params)`: executes one declared action.
- `ApplyFixture(JObject params)`: applies one declared fixture.

## Expected payloads
`manage_runtime_bridge invoke_action` forwards:

```json
{
  "action": "your_action_name",
  "args": {
    "example": 123
  }
}
```

`manage_runtime_bridge apply_fixture` forwards:

```json
{
  "fixture": "your_fixture_name",
  "args": {
    "seed": 42
  }
}
```

## Design rules
- Keep `GetState()` deterministic and serializable. Return strings, numbers, booleans, arrays, and objects only.
- Declare every public action and fixture in `Describe()`. Undeclared names are rejected by the package router.
- Prefer fixture names that set the game into a repeatable acceptance state.
- Make action names semantic, not implementation-shaped.
  - Good: `load_wave`, `advance_turn`, `open_inventory`
  - Avoid: `set_private_field`, `call_method`

## Error behavior
- Return `ErrorResponse("unknown action", ...)` when an action name is unsupported.
- Return `ErrorResponse("unknown fixture", ...)` when a fixture name is unsupported.
- Return `ErrorResponse("invalid args", ...)` when required inputs are missing or malformed.
- Keep error payloads data-only and include enough detail for the client to retry correctly.

## Typical workflow
1. `manage_editor(play)`
2. `manage_runtime_bridge(list)`
3. `manage_runtime_bridge(apply_fixture)`
4. `manage_runtime_bridge(get_state)`
5. `capture_game_view`

This keeps gameplay control semantic and makes screenshot-based acceptance practical.
