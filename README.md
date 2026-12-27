# DiffusionNexus Studio

The rebuild of DiffusionNexus on Electron.NET and Blazor. It runs alongside the current DiffusionNexus
app while features are rebuilt, and keeps its own settings and its own updates.

## Install

Download `DiffusionNexus-Studio-Setup-<version>.exe` from the
[Releases](https://github.com/Into-The-Latent/DiffusionNexus.Studio/releases) page and run it once.
From then on the app updates itself.

## Updates: Stable or Preview

The Updates page has two choices:

- **Stable**: full releases only.
- **Preview**: new builds before everyone else (GitHub pre-releases).

A downloaded update installs only when you click **Restart and install**. Switching back from Preview to
Stable keeps the newer Preview build until Stable catches up.

## The engine

Studio can write the captions of a dataset by itself. For that it sets up its own ComfyUI in a folder of its own, when you ask for it. It needs an
NVIDIA graphics card with at least 8 GB of memory, and up to 15 GB on the disk. A ComfyUI you already have is not touched. The Engine page shows it and removes it again.

## Licences

Studio uses only open-source software that is free for commercial use. Every package is listed in
[PACKAGE-INVENTORY.md](PACKAGE-INVENTORY.md); the notices that ship with the app are in
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

Design documents: [docs/superpowers/specs](docs/superpowers/specs).
