# Changelog
All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](http://keepachangelog.com/en/1.0.0/)
and this project adheres to [Semantic Versioning](http://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- `SolverSpace`: the solver's simulation origin for code that reads or writes the particle buffer directly (`Origin`, `ToSim`, `ToWorld`, `SubscribeRebased`). A solver with `SolverManager.SimulationOrigin` keeps positions relative to it; the members are found by reflection, so a solver without one is treated as origin (0,0,0). The net's path writes and draws through it: `SolverParticleSource` (anchor targets and rest positions), `ClothGrabber` (`_HandPosition`), `SolverLayerBoxCollider` (`_BoxCenter`), and `NetRenderer.shader` (adds the global `_SolverOrigin`). Fish, volumes and the articulated shader follow separately.
- Fish and volumes follow the simulation origin too: `SolverParticleEmitter` converts the spawn point before adding the rest offsets when it rewrites bodies; `SolverParticleModifierRunner` uploads volume centres, `_SpawnCenter` and motion targets in buffer space and shifts the recorded sleep poses on `OriginRebased` (new kernel `RebaseSleepPose`), so sleeping bodies are neither woken nor pulled by a rebase; `SolverArticulatedMesh.shader` adds `_SolverOrigin` once to the deformed vertex. `SolverReuse.ParkPosition` is documented as a buffer position.
- `SolverLayerBoxCollider`: a box collider with a `Collide With` layer mask. A particle's layer is the layer of the GameObject of the body that owns it (emitter, or cloth/rope beside `SolverClothParticles`/`SolverRopeParticles`); particles of a layer left out of the mask pass through, the rest are pushed and carried along with the box. Runs once per FixedUpdate after the solver's step. The layer of every particle is kept in a package-owned buffer (`SolverParticleLayers`) that `Respawn`/`Park`/`ResetToRest` do not touch.
- `SolverRenderProfile.renderingLayerMask` (default: the Default layer): with Light Layers on in the URP asset, a body is lit only by lights whose Rendering Layers share a bit with it. Articulated bodies are filtered in `SolverArticulatedMesh.shader` (main and additional lights; the mask reaches the shader through the property block as `_SolverRenderingLayerMask`, because `DrawMeshInstancedProcedural` cannot set a rendering layer). Rigid and hull bodies pass the mask in `RenderParams`, and their own material does the test. Ambient, reflections and shadow casting are not filtered.

### Fixed
- `SolverMeshRenderer` failed to compile on Unity 6000.6 (CS0619: `Object.GetInstanceID()` and `ChangeAssetObjectPropertiesEventArgs.instanceId` are errors there). The editor-only material resync now compares `EntityId`s: `GetEntityId()` on both editors, and the change event's `entityId` on 6000.6 or `instanceId` on 6000.3 (chosen by `UNITY_6000_6_OR_NEWER`). Behavior on 6000.3 is unchanged.

## [0.1.0] - 2026-07-28

### This is the first release of *\<Yu5h1Lib.FX.Unified-Solver\>*.

*Short description of this release*
