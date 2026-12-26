# Alpha 0.5.0 • engineering notes

Use matching builds on both peers. The asset manager scans scenes. New properties use the existing property dictionary. New gear and clutch states use the existing integer replication interface. Do not add a second input dispatcher in Part 2.

## Mounting and wiring

Mount the housing on a frame at its Z face. Weld the motor head to the lower port (local −Y). Use the upper flange (+Y) as output. Do not bridge the flanges with a frame block. Parts share power through physical welded bodies. A shorted pair of ports disables the coupling. Closed loops can stall and dissipate power.

| ID | Part | Controls |
|---|---|---|
| 200 | Gearbox | T/G shift up/down, −1 reverse, 0 neutral, 1–4 multiply the base reduction by 1, .65, .45, .32 |
| 201 | Differential | Side outputs share a +X sign convention. Lock 0 gives equal torque. Higher values add limited opposing torque. At 1 the coupling still has a torque limit. |
| 202 | Reducer | Adjustable ratio and efficiency |
| 203, 207 | Shafts | 1 and 2 m bearing-supported shafts |
| 204 | Angle drive | Fixed 45° output toward +X and +Y. No variable Cardan angle. |
| 205 | Clutch | Hold T/G to engage/disengage over 0.5 s |
| 206 | Disc brake | T brakes. Engagement sets parking brake fraction. Mount the case on the chassis and −Y on the wheel. |
| 208 | Ball joint | Passive point constraint |
| 209, 210 | Slide and steering rack | Bounded passive travel or A/D linear steering with midpoint return |
| 20 | Ram | T/G extends/retracts. Negative idle target uses original behavior. Float removes idle force. |

Use separate input pairs for shifting and operating a clutch. The controlBus property selects the source. A zero source follows the connected vehicle. Steering side −1 is left and +1 right. Enter wheelbase and track in metres on both bearings. The selected steering angle is the inside limit. A zero side disables correction.

## Measurements

Read public properties of the live handle on the simulating peer. Sample on demand. Servo exposes TargetRadians, MeasuredRadians, TrackingError, ReferenceRate, MeasuredRate and ArrivalSeconds. Arrival uses a 0.01 rad tolerance after the trajectory ends. Motor.TorqueLimitNm is the commanded ceiling. Jolt reaction torque is unmeasured. ContactSurface is nullable and the wheel slip estimate uses the upward contact on the wheel assembly. Transmission reports signed port RPM and applied coupling torques. Piston exposes ExtensionMeters and TargetMeters. Suspension.CompressionMeters is relative to the rest gap. Sum each live Assembly.Mass once per ControlGroup.

## Validation boundaries

The steering and hydraulic scripts are isolated Jolt fixtures. The HUD smoke script runs a real session. Validate asymmetric loads, rapidly reversed steering, network authority migration, old saves and long chains on device before release. Terrain uses 1 m height samples and merged 5 m material cells. Check narrow roads and abrupt movement outside the pinned radius. No Android package is required for this branch.
