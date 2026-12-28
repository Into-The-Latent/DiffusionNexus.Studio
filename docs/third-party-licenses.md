# Third-party licences

How DiffusionNexus Studio keeps track of the software it uses, and the rule it follows: **only
open-source software that is free for commercial use.** Adapted from the installer's
`docs/third-party-licenses.md`, plus a licence gate the installer does not have.

## The files

| File | What it is |
|---|---|
| `PACKAGE-INVENTORY.md` | **Every** package Studio uses, with licence, where it comes from, which project uses it, whether it ships, and whether it is allowed or an exception. Generated. |
| `THIRD-PARTY-NOTICES.txt` | The attribution for what ships: notices and licence texts. Generated, embedded in the app (Licences page) and copied next to the binaries. |
| `Scripts/Generate-ThirdPartyNotices.ps1` | Writes both files and runs the licence gate. |
| `Scripts/LicensePolicy.ps1` | The gate's rules (SPDX expressions, licence URLs, exceptions), tested by `Scripts/Tests/LicensePolicy.Tests.ps1`. |
| `Scripts/license-data/allowed-licenses.json` | The allow-list. |
| `Scripts/license-data/license-urls.json` | Licence URLs mapped to SPDX ids, for packages that declare only a URL. |
| `Scripts/license-data/exceptions.json` | Packages accepted although their licence is not on the allow-list. **The owner's decisions.** |
| `Scripts/license-data/supplements.json` | What no package graph expresses: Electron, the .NET runtime, the setup program's NSIS and 7-Zip parts, the build tools. |
| `Scripts/license-data/npm-inventory.json` | The npm packages packed into `app.asar`, from the last `-RefreshNpm`. |
| `Scripts/license-data/texts/` | Standard licence texts. |

## What is covered

- **NuGet:** the restore graph of every project under `src/` and `tests/`, transitive packages, test
  packages and build-only packages included. Using a package at all, not only shipping it, needs a
  licence that allows commercial use: FluentAssertions 8.x is the example the gate catches.
- **npm:** the packages packed into `app.asar`.
- **By hand (`supplements.json`):** Electron and its Chromium/Node.js components, the .NET runtime,
  NSIS and 7-Zip's `nsis7z.dll` inside the setup program, and the build tools (.NET SDK,
  electron-builder).
- **Not scanned:** electron-builder's own npm tree and GitHub Actions. They run on the build
  machine to make the app, and they are neither shipped nor used by the app. Their top level is
  recorded by hand above.

## The gate

A package passes when its licence expression is allowed: `OR` needs one allowed side, `AND` needs
both, and `X WITH exception` is decided by `X`. Allowed ids:

`MIT`, `Apache-2.0`, `BSD-2-Clause`, `BSD-3-Clause`, `ISC`, `Zlib`, `0BSD`, `Unlicense`, `CC0-1.0`,
`BlueOak-1.0.0`, `Python-2.0`

These are free for commercial use and have no copyleft. Changing the list is the owner's decision.

When the gate fails on a package:

1. **The package declares only a licence URL.** Open the URL. If it serves a licence on the
   allow-list, add the mapping to `license-urls.json`. That is a recognition, not an exception, and a
   builder may do it.
2. **Anything else** (copyleft such as LGPL, MPL, GPL or AGPL, a commercial or custom licence, a
   licence file): **stop and ask the owner.** If the owner accepts it, add an entry to
   `exceptions.json` with the package, the licence, a one-line reason, `"decidedBy": "owner"` and the
   date, and list it in the PR description. A builder never adds an exception on its own.

Accepted so far (2026-12-07):
- the Chromium and Node.js components inside Electron;
- 7-Zip's `nsis7z.dll` inside the setup program (LGPL-2.1, an unmodified separate plugin, licence text
  shipped).

Accepted on 2026-12-23 (#82), for Microsoft's ONNX Runtime, which runs the Gallery's "Check my pictures":
- Eigen (MPL-2.0), named in the notices of `Microsoft.ML.OnnxRuntime`.

The owner had also accepted the Intel Math Kernel Library (Intel Simplified Software License), which those notices named up to
version 1.31.0. **The notices of 1.32.0, the version Studio uses, do not name it any more** (checked 2026-12-24), so the owner took
that exception out again on 2026-12-24: the list holds only what is shipped. **If a later version names it again, that is a new
question for the owner**, not a reason to put the entry back.

What follows from Eigen's licence:
- the notices and the licence text are shipped (`THIRD-PARTY-NOTICES.txt`, sections 3 and 4; `LicensesPageTests`);
- Studio uses `onnxruntime.dll` as Microsoft built it and changes no file of Eigen's. A changed Eigen file would have to be
  published under the MPL.
- **Only the plain package `Microsoft.ML.OnnxRuntime`** (the processor alone) is covered. DirectML or any other execution
  provider needs the owner's own word.

**Look at `ThirdPartyNotices.txt` again when this package is updated:** the gate sees what `supplements.json` says of it, not what
the file names.

## The engine is not in the setup program

Studio can set up a ComfyUI of its own (#117). None of it ships with Studio, so it is in neither of the two generated files. It is downloaded on the user's
PC when they ask for it, from where its makers publish it, and it runs as a program of its own that Studio talks to over HTTP:

| What | Licence | From |
|---|---|---|
| ComfyUI | GPL-3.0 | its GitHub repository |
| `ComfyUI_Simple_Qwen3-VL-gguf` by KLL535 (the node pack that describes a picture) | MIT | its GitHub repository |
| `llama-cpp-python`, built by JamePeng (runs the model) | MIT | the releases of that GitHub repository |
| Python packages, PyTorch among them | their own | PyPI and PyTorch's index |
| `Qwen3-VL-8B-Abliterated-Caption-it`, as GGUF by mradermacher (the caption model) | Apache-2.0 | Hugging Face |

What follows from that:
- **No file of ComfyUI's or of a node pack's may be copied into this repo or into the setup program.** GPL-3.0 would then hold for what ships. The job Studio sends
  (`src/DiffusionNexus.Studio.Engine/Assets/caption.json`) was written for Studio.
- Another node pack or model is a change of the catalog's entry. Its licence has to allow commercial use; look it up before it goes in.

## Regenerating

```powershell
dotnet restore DiffusionNexus.Studio.slnx
dotnet publish src/DiffusionNexus.Studio.Electron -c Release     # only when npm packages may have changed
pwsh Scripts/Generate-ThirdPartyNotices.ps1 -RefreshNpm             # without -RefreshNpm: the committed npm inventory
```

Commit `THIRD-PARTY-NOTICES.txt`, `PACKAGE-INVENTORY.md` and `Scripts/license-data/npm-inventory.json`.

CI (`build.yml`) runs `pwsh Scripts/Generate-ThirdPartyNotices.ps1 -Check` on every push. It fails on
a disallowed licence, or when a committed file is out of date.

**Dependabot PRs** (#16): Dependabot changes package versions but not these files, so
`.github/workflows/dependabot-inventory.yml` regenerates `THIRD-PARTY-NOTICES.txt` and
`PACKAGE-INVENTORY.md` on every Dependabot PR that changes a `.csproj`, `global.json` or a
`Directory.*.props` file, commits them, and starts `build.yml` on that commit.
A disallowed licence still fails it: the script stops before it writes, so nothing is committed and the
owner decides. It does not refresh the npm inventory: an Electron.NET update (`.github/dependabot.yml`
group `electron-net`) needs `-RefreshNpm` after a Release publish, by hand, before it is merged.
Dependabot sends one PR per group (`electron-net`, `test-packages`, `packages`) and skips majors of
`Microsoft.Extensions.*` / `Microsoft.AspNetCore.*`, which follow the .NET version.
- Its commit carries `[dependabot skip]`, so Dependabot still rebases the PR over it, and the workflow
  then recommits.
- Its build tests the PR branch, not the merge with `main`: before merging a second Dependabot PR in the
  same week, comment `@dependabot rebase` on it, so it is regenerated on top of the first.
- GitHub may show "Approve workflows to run" after the bot's push. Approving is harmless (the inventory
  job skips itself; the build then runs on the merge with `main`).

ElectronNET installs its npm packages fresh on every build, by version range, so the packed versions
can move without any change in this repo. That is why the npm part is checked differently:
- `-Check` alone compares against the committed npm inventory;
- `-Check -RefreshNpm` only warns about version drift, though a disallowed licence still fails;
- the release build (`Scripts/Build-Package.ps1`) regenerates the notices from its own fresh scan, so
  the shipped notices match the shipped npm tree, and uploads the refreshed files as an artifact to
  commit.
