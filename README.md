# SubLens

**Read subtitles in your language while the movie plays.** SubLens is a Windows desktop app from [Xemory Systems](https://www.xemorysystems.com). Draw a box across the subtitles once. SubLens reads the words, translates them locally and puts the translation back over the scene.

[Download for Windows x64](https://github.com/ThePostleEffect/SubLens/releases/latest) · [Watch the comparison](https://github.com/ThePostleEffect/SubLens/raw/refs/heads/main/media/SubLens-demo.mp4) · [Build and test](Build.md)

![Spanish subtitles above and their live English replacement below on a generated twilight landscape](media/comparison.png)

## Get started

1. Install [Ollama for Windows](https://ollama.com/download/windows). Start it and download a local model with `ollama pull qwen3:4b`.
2. Extract the SubLens Windows release ZIP and open **SubLens.exe**. The .NET runtime and OCR models are included.
3. Turn on visible subtitles in your player. In SubLens, choose your language and click **Select subtitle area**.
4. Drag across the subtitle width. The dotted guide includes space for another line. Release the mouse and continue watching.

Press **Ctrl + Alt + S** or open SubLens from the taskbar to pause. You can adjust text size, set the source language manually or select a new area. See the [quick start](Quick%20start.txt) for troubleshooting.

![SubLens settings with automatic language detection, English translation and automatic text size](media/settings.png)

## Share what you see

Use **Display Capture** in OBS Studio or **Entire Screen** in a video call. Choose the monitor with the movie. Sharing a browser tab or just the movie window leaves out the translated layer. Check the rest of your desktop for private material before sharing.

SubLens reads the selected player window directly. Both recognition and background repair use the original video pixels while the translated words appear on a separate, capture-visible layer. This keeps the output from feeding back into the translator.

## Scope and privacy

- Designed for Windows 11 x64 with a Direct3D 11 graphics device. Choose among 59 target languages. Accuracy depends on the language, model, typeface, contrast and available hardware.
- Windows supplies a frame for the chosen window. Only the subtitle band is copied for processing. Recognized text goes to local Ollama over loopback. SubLens saves preferences and keeps recent image patches and repeated translations in memory. It writes no screen recordings or transcripts.
- Works with visible subtitles. It does not transcribe speech, change movie files or bypass protected playback. Some players render subtitles in a different window. Start with a local clip in a visible window.
- Background reconstruction is approximate. An original word can flash before recognition, and detailed scenes may show smudges. When the movie moves or changes size, select the area again.

## Contribute

Reports about a player, language or rendering issue are welcome. Include your Windows version, player, source and target languages, and whether you used OBS or screen sharing. Use a synthetic example and omit private screen content.

The SubLens code is released under the [MIT License](LICENSE). The bundled runtime, OCR packages and graphics libraries retain their [own licenses](Notices/Attribution.txt). Ollama and the translation model are installed separately.
