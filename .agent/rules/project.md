# Project Rules: itslearning-downloader

## Tech Stack
- **Language & Runtime:** C# (.NET console application).
- **Browser Automation:** `Microsoft.Playwright` for itslearning SSO login and data extraction.
- **Configuration:** Load environment variables from `.env` (e.g., via `DotNetEnv`). Never hardcode URLs, credentials, or local file paths.

## Environment Variables
- `ITSLEARNING_URL`: Base URL for itslearning (e.g., `https://sdu.itslearning.com`).
- `OBSIDIAN_VAULT_PATH`: Absolute path from root to the target folder in the Obsidian vault. Expand `~` to `Environment.SpecialFolder.UserProfile` if present.

## Authentication & Session Handling
- Store Playwright's `StorageState` in `auth.json` (must be in `.gitignore`).
- Always attempt to run in `Headless = true` mode first using `auth.json`.
- If redirected to the university SSO login page (or if `auth.json` does not exist), relaunch with `Headless = false`, wait for the user to complete login and reach the itslearning dashboard, and save the updated `auth.json`.
- Re-save `auth.json` at the end of every successful sync to keep refreshed cookies.

## Obsidian Output & File System Rules
- **Directory Structure:** `<OBSIDIAN_VAULT_PATH>/<Course Title>/<Lecture Title>/<Lecture Title>.md`
- **Filename Sanitization:** Strip or replace invalid filesystem characters (`/`, `\`, `:`, `*`, `?`, `"`, `<`, `>`, `|`) and trim trailing spaces/dots from both folder and file names.
- **Idempotency (Critical):** Never overwrite an existing `.md` file. If the file already exists, skip it so user notes are never lost.
- **Markdown Format:** Include basic YAML frontmatter (`course`, `lecture`, `date`) at the top of newly created files.

## Architecture & Testing
- Keep data fetching (`Fetcher`) decoupled from file creation (`Writer`) using clean `record` models (`Course`, `Lecture`) so an iCal or API fetcher can be swapped in later without touching the writer.
- Write unit tests for filename sanitization, path resolution, and idempotent file creation.