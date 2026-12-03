# Sekiro DualSense Mod Implementation Plan

Use subagent-driven-development for implementation and review. The installed FMOD proxy owns the game lifetime and audio output. A Windows x64 helper owns HID output and v6 HUD detection.

- [ ] Resolve the active tool in src/r2 from stable weapon data. Verify all ten families, empty slots, two saves and upgrade variants. Keep the v6 green marker and L2 report regression fixtures.
- [ ] Extend src/native/fmod_probe/dllmain.cpp to coalesce material and generic footfalls and emit a short low-gain pulse through the existing audio renderer. Check snow, wood, stone, rapid successive footsteps, disabling, and combat overlap.
- [ ] Start the bundled helper once on normal game initialization, pass the game PID, and clear both triggers on exit. Test disconnect, refocus, relaunch and isolated installations.
- [ ] Update src/gui and its publish inputs to install both payloads, preserve backups and restore safely. Add adjustable footstep intensity. Validate upgrades and conflicts against disposable game-directory fixtures before live deployment.
- [ ] Build x64 payloads and installer, document exactly what was tested, stage distributable files and verify a clean rebuild. Publish to the user's repository only after the live acceptance run succeeds.
