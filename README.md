# itslearning Downloader

Export lecture plans and attachments from [itslearning](https://itslearning.com) directly into your [Obsidian](https://obsidian.md) vault as Markdown notes.

Available as both a cross-platform **Desktop app** (Avalonia) and a **CLI**.

## Download (Recommended)

Download the latest self-contained build for your OS from the [Releases](https://github.com/emilnlsn/itslearning-downloader/releases/latest) page — no .NET SDK or Git required:

- **Windows (`win-x64`):** Extract the `.zip` and run `ItslearningDownloader\ItslearningDownloader.exe`.
- **macOS (`osx-arm64` for Apple Silicon, `osx-x64` for Intel):** Extract the `.tar.gz` and run `./ItslearningDownloader/ItslearningDownloader`.
- **Linux (`linux-x64`):** Extract the `.tar.gz` and run `./ItslearningDownloader/ItslearningDownloader`.

> **Note:** Keep the hidden `.playwright` folder next to the executable if you move the app. Releases are currently unsigned, so Windows SmartScreen or macOS Gatekeeper may show a warning on first launch.

## First-Time Setup (Desktop App)

1. If prompted that Chromium is missing, click **Install Chromium** (one-time Playwright browser install).
2. Enter your **itslearning URL** (e.g. `https://institution.itslearning.com`) and select your **Obsidian Vault Path**, then click **Save** (this automatically creates the local `.env` file).
3. Click **Sign In (SSO)** and complete login in the browser window. Your session is saved locally in `auth.json`.
4. Click **Load Courses**, choose the courses and options you want, and start syncing.

## Run from Source

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- Git

### Steps

```bash
git clone https://github.com/emilnlsn/itslearning-downloader.git
cd itslearning-downloader
dotnet run --project src/ItslearningDownloader.Desktop
```

## CLI Usage

If you prefer the command line instead of the desktop app:

1. Create a `.env` file in the repository root (or set environment variables):
   ```env
   ITSLEARNING_URL=https://institution.itslearning.com
   OBSIDIAN_VAULT_PATH=/path/to/your/obsidian/vault
   ```

2. Install the Playwright Chromium browser (first time only):
   ```bash
   dotnet run --project src/ItslearningDownloader -- --install-browser
   ```

3. Sign in via SSO:
   ```bash
   dotnet run --project src/ItslearningDownloader -- --login
   ```

4. Sync courses to your vault:
   ```bash
   dotnet run --project src/ItslearningDownloader
   ```

### CLI Options

| Flag | Description |
| --- | --- |
| `-h`, `--help` | Show help and exit |
| `--install-browser` | Install the Playwright Chromium browser binary |
| `--login` | Launch Chromium for interactive SSO login |
| `--all-courses` | Include unstarred courses in addition to starred courses |
| `--course <filter>` | Filter courses by title substring |
| `--skip-attachments` | Skip downloading attachments and omit attachment links |
| `--mock` | Use mock course data instead of live itslearning |

## Running Tests

```bash
dotnet test
```

## Notes

- `.env` and `auth.json` are git-ignored so your local paths and login session stay private.
- Existing notes in your vault are skipped rather than overwritten.
