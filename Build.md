# Build and test SubLens

## Build the Windows app

Use the .NET 10 SDK on Windows x64. The first restore needs access to NuGet. From the repository root run

```powershell
dotnet publish SubLens/SubLens.csproj -c Release -r win-x64 --self-contained true -o dist
```

The single executable includes the Windows desktop runtime and OCR weights. Include LICENSE and Notices when distributing it. Install Ollama and a Qwen3 model separately as described in the [quick start](Quick%20start.txt).

## How it works

1. The picker in Windows.cs draws a selection in physical monitor coordinates. ScanBand adds room for extra lines and restricts the search to the chosen monitor.
2. MovieWindow finds the top-level player below the center after the picker closes. MovieSource uses Windows Graphics Capture for that HWND, copies a D3D11 subregion to a staging texture and publishes the newest cropped pixels under a lock. The subtitle reader and overlay renderer get separate bitmaps. The desktop and the overlay are never used as fallback input.
3. SubtitleReader locates text and merges fragments by baseline. Automatic mode starts with PP-OCRv6 and checks other recognizers when confidence is low. Explicit source choices select script-specific models.
4. Watch confirms uncertain lines, suppresses repeats, cancels stale requests and clears the layer between cues. LocalTranslator sends text over loopback to a locally installed model. It requests no cloud model or runtime downloads.
5. Restore estimates the source ink and precomputes boundary samples for each cue. ClearFrame checks small patches against a recent caption-free frame. If those checks fail, the renderer uses the current frame instead.
6. Lettering fits and outlines translated text. The transparent, click-through form is a separate top-level window that display sharing can capture. Rendering uses a 32 ms target interval. The app stops the session if the selected window closes or changes bounds.

## Checks

Run on Windows with the player area clear. Translation checks require a running Ollama instance and a compatible local model.

```powershell
dotnet run -c Release --project Check -- --stress
dotnet run -c Release --project Check -- --lens
dotnet run -c Release --project Check -- --isolated
dotnet run -c Release --project Check -- --release dist/SubLens.exe
dotnet run -c Release --project Check -- --pixel
dotnet run -c Release --project Check
```

The stress and lens tests use generated subtitles. They check line wrapping, scene cuts, ink color, repair, cancellation and caching. The isolated test opens windows on a noninteractive test desktop. The release test launches the specified local build on a temporary desktop and checks startup and shutdown.

The optional pixel test needs an interactive hardware-accelerated Windows desktop with a spare lower-right corner on the primary monitor. It positions a synthetic player with one pixel on screen. Windows Graphics Capture reads the test player while DXGI desktop duplication and a display readback check a known one-pixel overlay marker. It verifies separate input and output, a changing subtitle and preserved focus. It does not record your desktop or connect to an OBS instance.

The optional `--visual` check renders the settings view off screen and regenerates the app icon. To make the comparison clip, put FFmpeg on PATH and run `dotnet run -c Release --project Check -- --motion comparison.mp4`. The lower panel exercises OCR, translation and composition on generated imagery. The comparison uses synthetic scenes.

For a hands-on check, use a local subtitled clip and OBS Display Capture on the same monitor. Confirm that the translated text appears in the preview and changes with the dialogue. Test one and two lines, a gap, pause, resume and a resize.
