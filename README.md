# Multi

A small Windows helper for people who need more than one Roblox desktop client open for development or testing.

Multi does not launch Roblox, sign in to accounts, read credentials, or send data to a server. It holds the desktop client's named Windows mutex and displays local client PIDs and start times. A Close button is available only when Windows can verify the Roblox executable and process identity, and it asks before terminating one.

Close existing clients yourself before enabling the mode; Multi never closes them automatically. Keep the window open while clients are running. It warns before releasing the instance lock if any clients remain.

## Get started

1. Install the Roblox desktop client from Roblox. The Microsoft Store client is not supported.
2. Build with the .NET 11 SDK on Windows, or download the Windows build artifact from GitHub Actions.
3. Start Multi before opening Roblox clients, then select Enable multi-instance.
4. Sign in through separate browser profiles or launchers and start each client normally.
5. Close all Roblox clients before disabling the mode or exiting Multi.

Build locally:

```powershell
dotnet build src/MultiRobloxInstance/MultiRobloxInstance.csproj -c Release
dotnet run --project tests/ContractChecks/ContractChecks.csproj -c Release
```

The app targets Windows 10 version 1809 or newer. The CI artifact is a self-contained x64 build; the source build uses the installed .NET desktop runtime.

## What it shows

The client list is intentionally local and minimal: process ID and start time. Multi does not scrape Roblox logs or call Roblox APIs to look up usernames, avatars, or experiences. If Windows cannot verify a process's start time and executable path, Multi keeps it counted but disables its Close button; close that client manually.

The teleport compatibility lock is best-effort: Multi opens the local cookie file without reading its contents. If that file is missing or Windows will not grant the exclusive lock, the app says so and leaves the rest of multi-instance mode available.

## SmartScreen

The source and CI build are not code-signed. SmartScreen uses both publisher and file reputation, so a new unsigned executable may warn; source changes cannot legitimately erase that reputation check. Consistent signing with a valid publisher identity can help reputation build over time, but does not guarantee the first-run warning disappears. We will not obfuscate the app, disable SmartScreen, or ask users to add antivirus exclusions. See [Microsoft's SmartScreen guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation).

## Scope and safety

This is an unofficial community utility, not affiliated with or endorsed by Roblox. Use multiple clients only where Roblox and the specific experience allow it. Do not use it for automation, farming, or evading game rules.

This repository is an independent implementation. It does not bundle code, artwork, or binaries from other multi-instance tools.

## Build checks

Every pull request and push to `main` builds the WPF app with warnings treated as errors and runs isolated checks for the Windows lock lifecycle. The app itself is not launched in CI.

## License

MIT. See [LICENSE](LICENSE).
