# .NET Upgrade Reporter

Scans a .NET codebase and creates a plain-English HTML report of what stands between it and modern .NET.

![Report for a sample app, showing each project's status and a staged upgrade plan](docs/report.png)

To see the full report, download [the sample](docs/sample-report.html) and open it in a browser.

It finds:

- frameworks that are out of support, or will be within 180 days
- old project formats and `packages.config`
- packages that are deprecated, vulnerable or tied to .NET Framework
- technologies with no direct replacement, such as Web Forms, Remoting and `BinaryFormatter`

It then suggests an upgrade plan: which projects to upgrade first, a rough effort size, and a checklist for each one.

The scan runs locally and only reads files. It never builds, restores, runs or uploads your code, and it stays offline unless you turn on one of the NuGet checks below. Files over 10 MB are skipped and noted in the report.

Reports describe weak points in a codebase, so treat them as confidential.

## Try it

On Windows, download the zip from the [latest release](https://github.com/JuanGoodman-24/dotnet-upgrade-reporter/releases/latest), unzip it and run this in that folder. You don't need to install .NET.

```powershell
.\DotnetUpgradeReporter.exe C:\path\to\your\solution
```

Windows may warn about an unknown publisher, because the app isn't signed.

To run it from source on any system, you need the [.NET 10 SDK](https://dotnet.microsoft.com/download). From this folder:

```sh
dotnet run --project src/DotnetUpgradeReporter -- samples/LegacyShop/LegacyShop.slnx
```

Then open `upgrade-report.html`. To scan your own code, pass a folder, `.sln`, `.slnx` or project file.

### Run it in a container

To scan code you don't trust, a container adds a second layer of protection. This one has no network access and can only read the code:

```sh
docker build -t dotnet-upgrade-reporter .
mkdir -p reports
docker run --rm --network none --read-only --cap-drop ALL --security-opt no-new-privileges \
  --user "$(id -u):$(id -g)" -v "/path/to/your/project:/code:ro" -v "$PWD/reports:/reports" \
  dotnet-upgrade-reporter
```

The report is saved in `reports`. The NuGet checks need network access, so they don't work with `--network none`.

### Options

| Option | Effect |
|---|---|
| `-o`, `--output <file>` | Where to write the report. An existing file is replaced. |
| `--include-outside` | Also read projects that a solution lists outside its own folder. Use it only with code you trust. |
| `--check-vulnerabilities` | Check package versions against NuGet's public vulnerability list. The list is downloaded and compared on your computer, so nothing about your code is sent. |
| `--check-deprecated` | Look up each package on nuget.org. **This sends your package names to NuGet**, including the names of private packages. |
| `--fail-on-blockers` | Exit with code 1 if there are blockers, for use in CI |

Exit code 2 means the scan could not run.

## Limits

This is a first look, not a full assessment. It uses text and XML searches, so it can miss problems or flag code that is never used. It covers C#, VB and F# projects, not C++. It doesn't evaluate MSBuild conditions, or check packages' own dependencies. Without `--check-vulnerabilities`, it only knows about a few vulnerable packages. Effort sizes reflect how many problems were found, not how long they take to fix. Support dates are built in and were last checked on 31 December 2026.

## Develop

```sh
dotnet test
```

There are three kinds of tests:

| Folder | What it tests |
|---|---|
| `Unit` | One part at a time, using data in memory |
| `Integration` | Parts working together, with real files and a stand-in for NuGet |
| `EndToEnd` | The finished tool, run as a separate program |

Every push to `main` and every pull request is tested on Windows and Linux, and in a container. A weekly run checks that the real NuGet service still works with the tool. To include macOS, run the CI workflow by hand from the Actions tab.

To publish a release, push a version tag from `main`:

```sh
git tag v0.1.0
git push origin v0.1.0
```

This tests the code again and runs the packaged app on Windows. If that works, it adds a .NET tool package, the Windows app and checksums to the Releases page. To practice without publishing, run the Release workflow by hand from the Actions tab.

The code in `src/DotnetUpgradeReporter` follows the steps of a scan:

| Folder | Job |
|---|---|
| `Scanning` | Finds projects and reads them as plain data. The only code that reads the scanned files. |
| `Analysis` | Applies the rules, support dates and upgrade plan to that data |
| `NuGetChecks` | The optional package checks. The only code that goes online. |
| `Reporting` | Writes the HTML report |

To add a rule, add an entry to `Analysis/Rules.cs`.

To report a security problem, see the [security policy](SECURITY.md).

See the [roadmap](ROADMAP.md) for what's next. Licensed under [MIT](LICENSE).
