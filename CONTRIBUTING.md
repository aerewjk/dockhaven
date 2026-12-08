# Contributing to Dockhaven

Thank you for helping. Bug reports, ideas, translations and code are all welcome.

## Report a bug

Open an issue with your Windows version, the Dockhaven version (Settings, About), what you did and what happened. Attach `%LOCALAPPDATA%\Dockhaven\app.log` if you can, after removing anything private.

## Fix a translation

Texts live in `Assets/Lang/<code>.json` (`es`, `fr`, `de`, `pt`, `ru`, `fa`, `ur`, `hi`, `id`, `zh`). Each file maps a text key (or an English sentence) to its translation. An empty or missing value falls back to English. Keep `{0}`, `{1}` placeholders as they are. English, Arabic and Turkish live in `Services/UiText.cs` and `Services/UiText.Arabic.cs`.

To add a new language: add it to `AppLanguage` in `Models/DockSettings.cs`, add a line to `UiText.Translated`, then create the JSON file. `python tools/translate.py tools/en_keys.json <code>` makes a machine-translated first draft (it uses a public web translation endpoint; review the result). `Dockhaven.exe --dump-text out.json` writes every English text, which is the template.

## Build and test

See the README. Before you open a pull request:

1. `dotnet build -c Release` has no errors.
2. The built-in `--check` run ends with `PASS all checks`.
3. New behaviour has a check in one of the `Checks.*.cs` files when it can be tested.

## Style

Follow the code around you. Keep changes small and focused. No new dependency without a good reason.
