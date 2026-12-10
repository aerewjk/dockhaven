# Contributing to Dockhaven

Thank you for helping. Dockhaven is a free, open-source Windows 11 dock, and it gets better with every bug report, translation fix, idea and pull request. You do not need to be an expert: many tasks below need no code at all.

New here? Pick an issue labelled [**good first issue**](https://github.com/tigrisloop/dockhaven/labels/good%20first%20issue) or [**help wanted**](https://github.com/tigrisloop/dockhaven/labels/help%20wanted), say "I'll take this" in a comment, and ask questions in [Discussions](https://github.com/tigrisloop/dockhaven/discussions).

By taking part you agree to follow the [Code of Conduct](CODE_OF_CONDUCT.md). Contributions are accepted under the project's [MIT licence](LICENSE).

## Ways to help

| You can... | How |
| --- | --- |
| **Test** on your hardware | Different monitors, scaling, laptops, keyboards, languages. Report what breaks. |
| **Report a bug** | Use the [bug template](https://github.com/tigrisloop/dockhaven/issues/new?template=bug_report.md). Attach `%LOCALAPPDATA%\Dockhaven\app.log` after removing anything private. |
| **Suggest a feature** | Use the [feature template](https://github.com/tigrisloop/dockhaven/issues/new?template=feature_request.md). Say what you want to do, not only what to build. |
| **Fix a translation** | See [Translations](#translations). Native speakers are the most valuable reviewers. |
| **Write code** | See [Build and test](#build-and-test) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md). |
| **Improve the docs** | The README, this file and `docs/` are all editable. Typos welcome. |
| **Spread the word** | Star the repo, share screenshots, tell a friend who dislikes the Windows taskbar. |

## Build and test

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows 11 (x64).

```powershell
git clone https://github.com/tigrisloop/dockhaven.git
cd dockhaven
dotnet build -c Release
dotnet run -c Release
```

Dockhaven ships with a built-in self-test that drives the real app (windows, keyboard, display and settings checks). It uses your mouse and keyboard for a few minutes, so leave the PC alone while it runs:

```powershell
dotnet publish -c Release -p:PublishProfile=WindowsPortable -o out
.\out\Dockhaven.exe --check report.txt
```

The run ends with `PASS all checks`. Two checks that move real windows can fail once if something else steals focus; run again before assuming a bug. Run from a published folder, not from `bin\`.

Useful developer flags: `--check <report>`, `--check-updater <report>`, `--settings` (open Settings), `--dump-text <file>` (all English texts), `--preview-shot`, `--island-shot`, `--alttab-shot` (render UI to PNG without opening windows).

Dockhaven replaces the Windows taskbar. If a test build leaves it hidden, run **Dockhaven Recovery.exe** (built next to the app) to bring it back.

## Pull requests

1. Open or comment on an issue first for anything bigger than a small fix, so we agree on the approach.
2. Fork, branch from `main`, and keep the change small and focused. One topic per pull request.
3. Follow the code around you. No new dependency without a good reason.
4. `dotnet build -c Release` has no errors or new warnings.
5. Add a check in a `Checks.*.cs` file when the behaviour can be tested, and run `--check`.
6. Add or update texts in every language file when you add user-visible text (an empty value falls back to English).
7. Include a screenshot or short video for any visual change, at 100% and at a high scaling such as 200%.
8. Explain what you tested and what you could not test.

Commit messages: a short imperative first line ("Fix Start menu height on small screens"), then details if needed.

Maintainers review as time allows, usually within a week. A review is feedback on the change, not on you.

## Translations

Texts live in `Assets/Lang/<code>.json` (`es`, `fr`, `de`, `pt`, `ru`, `fa`, `ur`, `hi`, `id`, `zh`). Each file maps a text key (or an English sentence) to its translation. An empty or missing value falls back to English. Keep `{0}`, `{1}` placeholders as they are. English, Arabic and Turkish live in `Services/UiText.cs` and `Services/UiText.Arabic.cs`.

All languages except English, Arabic and Turkish are machine translated and need native review. Open the app in your language, look for awkward or wrong texts, fix them in the JSON file and send a pull request. You do not need to build the app: editing the file on GitHub is enough.

To add a new language: add it to `AppLanguage` in `Models/DockSettings.cs`, add a line to `UiText.Translated`, then create the JSON file. `python tools/translate.py tools/en_keys.json <code>` makes a machine-translated first draft (it uses a public web translation endpoint; review the result). `Dockhaven.exe --dump-text out.json` writes every English text, which is the template.

## Security

Do not report security problems in public issues. Use [private vulnerability reporting](https://github.com/tigrisloop/dockhaven/security/advisories/new). See [SECURITY.md](SECURITY.md).
