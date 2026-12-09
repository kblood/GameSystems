# GameSystems for Unity

Engine-free C# kits for the OpenCity Unity client (`kblood/OpenCityUnity`), following the `godot/` pattern. The JS
extensions stay the source of truth; these are ports with goldens generated from the JS.

```
unity/
  Packages/com.gamesystems.<kit>/
    package.json
    Runtime/Core/      asmdef with noEngineReferences: true; plain C# (double maths, no Burst, no Unity.Collections)
    Runtime/Unity/     the Unity adapter (MonoBehaviours, Burst jobs), when the kit has one
    Tests/             goldens generated from the JS exports
    LICENSE-NOTES.md
  dotnet/<Kit>/        hand-written SDK-style project (netstandard2.1, C# 9 like Unity) globbing Runtime/Core/**/*.cs
  dotnet/<Kit>.Tests/  NUnit tests over it, run with `dotnet test` (no editor, no Unity licence)
```

The `dotnet/` projects live outside the packages, so Unity never sees them. The "never commit `*.csproj`" rule of the
Unity repo applies to Unity-generated project files only.

## Kits

| Kit | What | Test |
|---|---|---|
| `com.gamesystems.core` | `Mulberry32` (bit-exact with `extensions/world-layout/geometry.js`), `OriginShift` (768 m floating-origin bookkeeping in doubles) | `cd unity/dotnet/GameSystems.Core.Tests && dotnet test` |

## Using a kit from OpenCityUnity

GameSystems is too large (over 300 MB) for a Unity git-URL dependency, which clones the whole repository. OpenCityUnity
will fetch the pinned `unity/Packages/<kit>` folders at a commit (sparse) and reference them with `file:` paths; until
then the kits are built and tested here with `dotnet test`.
