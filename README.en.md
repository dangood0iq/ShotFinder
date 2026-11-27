# ShotFinder

[Русский](README.md)

ShotFinder is a Windows desktop utility that finds screenshots and photos by the text inside them. Choose a folder, type a phrase you remember, and preview the matching image next to the recognized text.

![ShotFinder finding the phrase “access denied” inside a screenshot](docs/shotfinder-en.png)

The app checks the selected folder at startup and automatically picks up changes while it is open. The local index lets you search previously recognized photos straight away. PNG, JPG, BMP, and TIFF files in the selected folder are supported.

The app runs locally and uses the installed Russian and English Windows OCR models. It was tested on 64-bit Windows with .NET Framework 4.8 and both models installed. Click **English** to change the interface language. The app remembers your choice. File paths and extracted text are stored under `%LOCALAPPDATA%\ShotFinder`.

## Build and test

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\build.ps1 -Test
.\dist\ShotFinder.exe
```

Tests render sample images and exercise the real OCR engine, startup indexing, live folder updates, and the image preview.
