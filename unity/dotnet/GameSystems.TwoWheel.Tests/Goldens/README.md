The two bike specs are byte-for-byte copies from the OpenCityUnity checkout's
`Assets/OpenCity/TwoWheel/Resources/TwoWheelData/` directory. Update them from the OCU source when the contract changes.

`steady-turns.json` records the engine-free 120 Hz reference runs from `TurnTests`. The fitted radius uses
the centre of mass positions over a complete lap after settling. The fit and thin-tyre equation are checked
independently on every run. To regenerate the table, set `TWO_WHEEL_WRITE_GOLDEN` to the destination JSON
path and run `dotnet test --filter FullyQualifiedName~SteadyTurns`.
