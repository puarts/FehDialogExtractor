# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Windows-only WPF tools (.NET 10, `net10.0-windows10.0.22621.0`) that pull text and data out of Fire Emblem Heroes (FEH) videos/images and Fire Emblem Shadows news pages. UI strings, logs, comments, docs and commit messages are in Japanese.

## Commands

Run from the repository root.

```powershell
dotnet build FehDialogExtractor.slnx

dotnet run --project FehDialogExtractor       # or FehVideoOcr / FeShadowsNewsImporter

dotnet test FehDialogExtractor.slnx    # or one project: FehDialogExtractorTest / FehOcr.CommonTest / FehVideoOcrTest / FeShadowsNewsImporterTest

# One class / one method
dotnet test FehVideoOcrTest --filter "FullyQualifiedName~SkillDatabaseTests"
dotnet test FehOcr.CommonTest --filter "Name=CalculateCorrelation_UsesRequestedSampling"

# Fast, offline tests only
dotnet test FehDialogExtractor.slnx --filter "FullyQualifiedName!~OcrServiceTests&FullyQualifiedName!~HeroI&FullyQualifiedName!~ApplicationOcrTests&Name!=TestHtmlToDatabase"
```

There is no separate lint step. The build currently emits many known warnings (NU1603, NU1701, MSB3270, nullable).

### Sibling repository required

The solution and `FehOcr.Common` reference `../SnippingToolOcrSharp/SnippingToolOcr/SnippingToolOcr.csproj`, **outside this repository**: a clone of https://github.com/ksasao/SnippingToolOcrSharp with local uncommitted changes to `Ocr.cs` (throws instead of writing to stderr, and copies the OCR DLLs into the app's base directory). A fresh upstream clone lacks these changes.

The `SnippingToolOcr/` folder in this repository is a copy of that modified source and is not part of the build; `SnippingToolOcrSharp/` here holds only an empty `Ocr.cs`. Editing either has no effect on the apps.

### Tests that depend on the machine

- `OcrServiceTests.SnippingToolOcrTest` (FehVideoOcrTest) compares real OCR output for images in `FehVideoOcrTest/Resources` with exact strings, so results vary with the installed Snipping Tool's OCR model.
- `HeroInfoExtractorTests` (FehVideoOcrTest) also uses real OCR, and a temporary copy of `FehVideoOcrTest/Resources/feh-heroes.sqlite3`.
- `OcrServiceTests.SnippingToolOcrTest2` (FehVideoOcrTest) reads a hard-coded capture folder under `FehDialogExtractor/bin/Debug`.
- `ApplicationOcrTests.AzureVisionOcrTest` (FehDialogExtractorTest) needs the git-ignored `FehDialogExtractor/azurevision.json` (`Endpoint`, `ApiKey`). The API call itself is compiled out.
- `ApplicationOcrTests.ExtractSampleImage_ReturnsTextOrEmpty` (FehDialogExtractorTest) downloads `jpn.traineddata` when it is missing. It uses `SampleImage2.jpg` from `FehOcr.CommonTest/Resources`.
- Tests read resources directly from the project folders (`../../../Resources` from the output directory); do not copy them to the output directory at build time.
- `HtmlToDatabaseTest` fetches live news pages and compares against a temporary copy of `F:\trunk\Websites\fire-emblem.fun\db\fe-shadows.sqlite3`; it is inconclusive if that file is missing. `HtmlImportRegressionTests` covers the same parser offline through `ImportTopicHtml`.

## Architecture

Three independent apps, split out of what was originally one (`FehDialogExtractor`), plus a shared library:

- **FehDialogExtractor**: general capture, image OCR (selectable engine) and face cropping. MVVM: `MainViewModel` holds commands and settings; `MainWindow.xaml.cs` handles window chrome, zoom and drag-and-drop OCR.
- **FehVideoOcr**: captures skill-introduction videos, OCRs them, and registers skills in SQLite. Code-behind only, no view model.
- **FeShadowsNewsImporter**: downloads a Shadows news page and registers disciples and magics in SQLite. Does not use the shared library.
- **FehOcr.Common**: `OcrService`, `WebCaptureService` and `VideoCaptureService`, used by the first two apps (`VideoCaptureService` only by FehVideoOcr).

Namespaces do not follow projects: `OcrService` (in `FehOcr.Common`) and `SkillInfoExtractor` / `ExtractedMessage` (in `FehVideoOcr`) live in `FehDialogExtractor.Sevices`. The `Sevices` misspelling is used consistently in folder and namespace names.

### Capture

`WebCaptureService.RunAsync` screenshots a WebView2 at an interval. With correlation enabled it compares 160x90 grayscale thumbnails and saves a frame only after it has stayed stable for at least one comparison and then changed (or capture stopped), giving one image per scene. Settings are passed as `Func<>` so they can change during capture. It always saves to a folder.

`VideoCaptureService.RunAsync` instead seeks the page's `<video>` element and copies frames through a canvas, so window size and playback do not matter. It hands each frame to a callback as an in-memory `ImageSource` and writes nothing itself. 「動画から英雄とスキルを登録」 keeps the frames in memory and saves them only when the debug option (`IsCaptureImageSavingEnabled`, off by default) is on. Frames may arrive out of order; sort by `Name`. Both share `StableFrameSelector`. Some screens never become stable because the background keeps moving (the 「魔器英雄 参戦!」 title, hero images with drifting particles), so `VideoCaptureService` also uses `TitleFrameSelector`, which looks for static text edges in two fixed bands. Its script runs through the DevTools `Runtime.evaluate` call because `ExecuteScriptAsync` does not await promises. YouTube picks a low resolution for small players, so the script requests 1080p through the undocumented `movie_player` API, and a frame is only accepted once both time and resolution match (the first frame after a quality switch is stale).

### OCR

`OcrService.ExtractTextFromImage` dispatches on `OcrMethod` (Tesseract, WinRT, AzureVision, SnippingToolOcr). SnippingToolOcr is the default in the UI and the only engine used for skill extraction, because it returns line coordinates. It calls `oneocr.dll` from the installed Windows Snipping Tool.

Readers take an `ImageSource` (a file path converts implicitly, or PNG bytes in memory) and call the `ConvertToText` extensions in `OcrExtensions`, which never write temporary files. Do not use `Ocr.ConvertToText(string)` from the sibling project: it leaks about 100 MB per call by reloading the model, and it rescales images that are not 96 DPI.

### Skill extraction (FehVideoOcr)

1. `SkillInfoExtractor.ExaminesIsSkillInfoImage` accepts images with 「習得可能スキル」 in the first three lines.
2. `ExtractSKillInfos` OCRs the image twice: a version with dark pixels blacked out supplies names and descriptions, and the original fills in missing skill types and special (奥義) counts.
3. `ExtractSkillMessages` groups lines into `ExtractedMessage`s by font height and position (`IsPartOfMessage`).
4. `ExtractedMessage.ToString()` joins wrapped lines and fixes common misreadings using the tables at the top of that class.
5. `ExtractSkillInfos` is a state machine over messages that recognises might, range, special count and passive A/B/C icons, including the characters those icons are commonly misread as.

Line grouping uses pixel thresholds tuned for screen captures about 1000px high. Larger images (1080x1920 from `VideoCaptureService`) scale those thresholds and use a higher dark-pixel threshold, because more of the dimmed background becomes readable.

OCR accuracy fixes usually mean adding to these tables and prefix sets; each entry affects every image, so rerun `SnippingToolOcrTest`.

### Hero extraction (FehVideoOcr)

`HeroInfoExtractor` finds the `CV:` and `イラスト:` lines by OCR and takes the larger line just above `CV:` as the name; images missing any of these are not hero images. The gold lettering is misread even on clean images (カミラ → カビンー), so `HeroNameReader` re-reads enlarged crops and votes, preferring names in the reference data.

Capture often saves the same hero several times because only the background colour changes. `ExtractHeroInfos` merges consecutive hero images with the same staff into one result, voting on text and taking the best-scoring icons. A name that is neither known nor read at least twice sets `IsNameReliable` to false, and such heroes are never registered.

`HeroIconClassifier` searches the area right of the name for weapon and move icons, using masked multi-scale template matching (Emgu.CV) against `FehVideoOcr/Resources/*Icons`. Sizes are normalized by the height of the name text because capture and icon sizes are unrelated.

Legendary (伝承) and mythic (神階) heroes have a season icon at the top right. `ClassifySeason` matches only the centre of the icon, because the rim colour varies between heroes and another icon overlaps it, and uses a stricter threshold since most heroes have no such icon. The season sets `name` (`伝承○○` / `神階○○`), `special_type` (`|伝承風|`; 大地 is written 地) and `how_to_get`.

The hero kind comes from the 「魔器英雄 参戦!」 title shown before the epithet (`HeroKindReader`), linked to the next hero by `HeroEpithetTracker`. It sets the `name` prefix, `special_type` and `how_to_get`. 超英雄 is different: it is shown once at the start, applies to every hero in the video, can combine with another kind (`|魔器|` + 超英雄), and its name prefix (浴衣 etc.) is never shown. 新英雄 is likewise shown once and sets `how_to_get` to ガチャ for heroes without a kind. 比翼 and 双界 have no title; they are recognised by the 「比翼スキル」/「双界スキル」 panel after the hero image. 救世 heroes have legendary season icons (`|救世火|`), so the displayed kind takes precedence over the season.

The epithet (二つ名, `epithet` column) is not on the hero image but on the image shown just before it. `ExtractHeroInfos` therefore needs images in display order: `HeroEpithetReader` recognises the slanted one- or two-line text by angle and position and votes over several crops, and `HeroEpithetTracker` links it to the following hero, or to none if too many other images lie between.

Skills come from the 「習得可能スキル」 screens shown between a hero's image and the next hero's. `HeroSkillReader` does not reuse `SkillInfoExtractor`, which loses some names; it takes only the large text lines, strips misread icons, and matches names against the skills DB. New skills are normally not registered yet, so when nothing matches it re-reads crops at several sizes and `Decide` votes: a stable reading is a new skill even if it resembles a registered one (柔剣4 / 剛剣4), an unstable one is corrected. Names differing in stat characters, digits or 初撃/追撃 are different skills, so they are never corrected into each other. When readings disagree, one whose parts around 「・」 occur in registered skills wins, and `Merge` decides again from the readings of all images showing the same skill. A second weapon means a hero image was missed, so those screens are returned as a `HeroScene` without a hero. Heroes do not necessarily have every skill type, so gaps are normal and must not be reported. `skills` is stored as `|武器|補助|奥義|A|B|C|`. On registered rows only `skills`, `special_type` and `how_to_get` are filled in, and only when empty, because existing values include later additions.

`HeroOriginDetector` reads the game title logos at the top. Their subtitles are tiny and misread in consistent ways (覚醒 → 党醒), so it re-reads an enlarged crop and picks the known title with the most matching characters, returning nothing when titles cannot be told apart. New games must be added to its tables. When no logo is readable, the origin comes from `HeroReferenceData` if the character's series decide it, then from `EstimateOriginsFromSqlite3Db` (registered heroes with the same name and voice actor).

`HeroReferenceData` corrects OCR results using `feh-staff.sqlite3` and `feh-original_heroes.sqlite3` in the same folder as the target database; both are optional. New staff may be unregistered, so a name is only replaced when exactly one registered name is close enough, and staff names under 4 characters are never replaced (近藤唯 and 近藤隆 are different people). Anything else becomes an entry in `HeroInfo.Notes`. `series` and `origin` spell some titles differently (外伝 → Echoes).

`pure_name`, `illustrator` and `cv` are stored as `|a|b|`. For other heroes `name` gets the recognised name as a placeholder because the image does not show the full one. The colour goes in the `type` column and is derived from `weapon_type`. `origin` is `a|b` without outer bars. Duplicates are detected by `pure_name` (with or without 男/女), `weapon_type`, `move_type` and `epithet`, which together are unique; the first three alone are shared by over 100 groups of alternate versions. The first illustrator is only a fallback, for when an epithet is missing or merely similar (possibly misread); later illustrators drew resplendent costumes and are ignored. Enemy-only rows, named `…(敵)`, are never matched.

### Joint registration (FehVideoOcr)

`HeroSkillRegistrar.Register` is the entry point for both 「動画から英雄とスキルを登録」 (capture to memory, then register) and the image-folder button. In one pass it writes new skills to the skills DB and heroes to the heroes DB, always with the same skill name. Names come from `HeroSkillReader`; description, count and might come from `SkillInfoExtractor`, matched by `FindSkillInfo`, and are filled in from `HeroSkill.DescriptionLines` / `Count` when that misses them.

Anything the user should double-check goes into `RegistrationResult.Messages` and is shown in the tool, never written to a DB.

`SkillName.Normalize` unifies symbols in every skill name written: middle dots become full-width `・`, other symbols (`+`, `!`, `&`) half-width.

### Databases

Both importers write to an existing database chosen by the user and never create tables. Rows that already exist are skipped, not updated (except empty `skills`, `special_type` and `how_to_get` in `heroes`). `AddSkillRowsToSqlite3Db` stores `-1` as NULL. The Shadows importer reads the actual columns of `disciples` and `magics` and fills only those that exist.

### User settings

Each OCR app keeps `%LOCALAPPDATA%\<AppName>\user-settings.json`. FehVideoOcr falls back to FehDialogExtractor's file on first run, so keep the shared property names compatible. `SelectedOcrSettingTabIndex` is stored with a +1 offset.

## Project rules (from .github/copilot-instructions.md)

- Name settings types generically and keep them flat, rather than after one feature, so that shared settings can be added later.
- Test face recognition with the real images in `FehDialogExtractorTest/Resources/FaceRecognitionInputImages`, not generated ones.
