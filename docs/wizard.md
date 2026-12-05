# Create a Playable Race

Project → Create a playable race opens a five-step wizard. Each step calls code that already exists. Optional steps can be skipped.

1. Create a project, or open a folder that already has `Project.json`. Create calls the existing project creator and leaves the project ChrRaces id unset.
2. Store the race name and faction from the text boxes. The race id stays unset unless a number is typed. The wizard does not load a library snapshot, so it does not copy Gilgoblin. The stored race starts as a name and a faction only.
3. Pick a male model file. The path is stored only when that file is on disk. A missing path leaves the step incomplete and does not write the path.
4. Optionally pick a death sound wav. Skip stores nothing. A chosen file uses the existing sound assignment and is copied into `Sounds/` only when the wav exists.
5. Run the existing project export. The window shows `Failed` or `Ok`, then the text of `validation.txt`.

## What this wizard does not do

- It does not write DBC, MPQ, SQL, or C++ files.
- It does not copy Gilgoblin or any other library race, and it does not change the library snapshot.
- It does not invent spells, racial abilities, descriptions, or a female model path.
- It does not fill a missing male model, and it does not treat a missing file as a completed step.
- It does not assign attack or footstep sounds. Death is optional and can be skipped.
- It does not turn a missing female model into an Ok export. The existing export still returns Failed when the female path is missing.
- It does not download an archive, open an MPQ, or edit the three GitHub source repositories.
