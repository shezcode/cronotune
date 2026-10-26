# Personal volume verification (#146)

Verified on 2026-10-26.

## Automated checks

`cd frontend/client && npm test -- --watch=false`: 562 tests passed across 39 files.
Coverage includes default/restored/invalid preferences, denied storage access and failed writes,
preview and Outcome cue gain changes, shared output, mute/zero transitions, suspended-context
recovery, independent media autoplay refusal, and availability without a preview, between Tracks,
on devices excluded by Audio mode, and during a Pause. Existing playback, seeking, interruption,
Track identity and Outcome cue tests remain passing.

`npm run build`: production build passed. The existing Lobby CSS budget warning remains.
The CI production-bundle search for `app-playtest-panel|/api/dev/` found no matches.

## Browser verification

Tested installed Google Chrome 156.0.8078.47 on Linux, headless through Playwright, using the
fake backend and deterministic same-origin WAV responses for preview and both Outcome cue URLs.
The T3 browser could not launch because the host's AppArmor configuration blocks its sandbox;
the installed Chrome was used with `--no-sandbox` for these local checks.

- No personal volume control on the landing page or in the Lobby; present after starting a game.
- Labelled native range, percentage, keyboard ArrowLeft/ArrowRight and touch tapping worked.
  Touch was emulated in Chrome at 375px; the header also fit at 320px with no horizontal overflow.
- The control stayed visible and usable during a Pause, above the paused board.
- A Web Audio analyser connected after the application's actual gain node measured preview RMS
  of approximately 0.2598 at 100% and 0.1293 at 50% (ratio 0.4976).
- For each correct/incorrect Outcome cue path, the deterministic signal's RMS at 25% was one
  quarter of its RMS at 100%, within 0.03. This verifies routing/attenuation, rather than asserting
  only the gain parameter. The fixture substitutes the sound content; it does not assess cue quality.
- Suspending the real AudioContext and then pressing an arrow key resumed it at the selected gain.
- Mute retained 32%, unmute restored its gain, and unmute at zero selected 50%.
- Refresh restored 37% to the gain node during application initialization.
- axe-core 4.10.3 reported no violations within the personal volume component.

## Physical Safari verification outstanding

No physical iPhone/iPad or Safari browser was available. Chrome touch emulation does not verify iOS.
Before treating iOS acceptance as verified, run on an iPhone and iPad in Safari:

1. Clear the saved preference, start a game, and confirm the very first preview is attenuated to 50%.
   Compare 25%, 50%, and 100% using device audio capture or loopback measurement, keeping device
   output volume fixed. Check the correct and incorrect Outcome cues as well as previews.
2. Adjust by touch, mute/unmute a positive level, then select zero and unmute (must become 50%).
3. Refresh and join another Room; check that the saved level is applied before either sound plays.
4. Unlock from an initial tap, play successive Turns, seek, pause/resume, and recover after a phone
   call or background interruption. Confirm the context resumes at the selected level without a
   full-volume burst, and that blocked playback still recovers on a tap.
5. Check the slider with VoiceOver, during a Pause and between Tracks, and on a device excluded by
   ActivePlayerOnly. Confirm it never changes playback eligibility or another player's level.
