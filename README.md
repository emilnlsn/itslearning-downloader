# itslearning Downloader

Export lecture plans and attachments from [itslearning](https://itslearning.com) directly into your [Obsidian](https://obsidian.md) vault as Markdown notes.

Available as both a cross-platform **Desktop app** (Avalonia) and a **CLI**.

## Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- Git

## Quick Start (Desktop App)

1. Clone the repository:
   ```bash
   git clone https://github.com/emilnlsn/itslearning-downloader.git
   cd itslearning-downloader
   ```

2. Run the desktop application:
   ```bash
   dotnet run --project src/ItslearningDownloader.Desktop
   ```

3. Inside the app:
   - If prompted that Chromium is missing, click **Install Chromium** (one-time Playwright browser install).
   - Enter your **itslearning URL** (e.g. `https://institution.itslearning.com`) and select your **Obsidian Vault Path**, then click **Save** (this automatically creates the local `.env` file).
   - Click **Sign In (SSO)** and complete login in the browser window. Your session is saved locally in `auth.json`.
   - Click **Load Courses**, choose the courses and options you want, and start syncing.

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
