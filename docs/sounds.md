# Sounds

Attack, death, and footstep can each be assigned a local `.wav` or `.ogg`. The assignment is stored in the open project's `Sounds/events.json`. The source file is copied into `Sounds/` only when that file is on disk. A path that is not on disk is an error, and the assignment is not stored. This pass does not build the race wizard or the spell editor.

## WAVE header

The fixture is a PCM RIFF WAVE file, written in the order published for that format. `RIFF` and the chunk size come first, then `WAVE`. The `fmt ` chunk follows. Its data starts with the format tag, then the channel count, then the sample rate. The fixture uses format tag 1 (PCM), 1 channel, and 22050 Hz. Four 8-bit samples follow in the `data` chunk. The reader finds the `fmt ` chunk by its id and reads those two fields. It does not assume every WAVE file is 44 bytes.

## Assignment

`Sounds/events.json` is format version 1. Each stored event has the full path of the source file and the project-relative copy, `Sounds/attack.wav`, `Sounds/death.ogg`, or `Sounds/footstep.wav`. Undo removes that entry from `events.json`. It does not delete the original source file. The copy in `Sounds/` is left in place.

Play calls `PlaySound` in `winmm.dll` for an assigned `.wav` and reports whether that call returned true or false. An `.ogg` assignment is stored and copied, and Play does not call an audio API for it.
