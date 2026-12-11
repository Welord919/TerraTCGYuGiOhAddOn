# TerraTCG: Yu-Gi-Oh! Add-On

A tModLoader add-on for [TerraTCG](https://github.com/westphallm1/TerraTCG), expanding its card collection with Yu-Gi-Oh!-inspired cards, card packs, structure decks, Fusion and Xyz monsters, and additional card mechanics.

> \*\*For players:\*\* This is the source-code repository. For the full mod description, screenshots, release information, and player-facing instructions, visit the \[Steam Workshop page](https://steamcommunity.com/sharedfiles/filedetails/?id=3853736920).

## What this add-on contains

* Additional collectible cards and themed packs, including Legend of Blue-Eyes White Dragon and Rise of Gaia.
* Structure decks, including Normal Fusion and Deck Draw.
* Fusion and Xyz monsters, with an in-game Fusion Book for recipes, summon preferences, and keyword explanations.
* Glossy card variants and card-token collection features.
* Optional cross-mod features for Naturium Mod.

See [`CARDLISTS.md`](CARDLISTS.md) for the card and structure-deck lists included with the source.

## Dependencies

* **TerraTCG** — required. This add-on extends TerraTCG and is not a standalone card game.
* **Naturium Mod** — optional. When installed, it enables the add-on's Naturium cross-mod integrations.
* **tModLoader** — required to build and run the mod.

## Source setup and building

This repository is intended to be placed directly inside the tModLoader `ModSources` folder, with the folder named `TerraTCGNaturiumAddOn`:

`Documents\\My Games\\Terraria\\tModLoader\\ModSources\\TerraTCGNaturiumAddOn`

The project imports `..\\tModLoader.targets`, so keep the repository folder directly under `ModSources` when building with the normal tModLoader development setup.

1. Install Terraria and tModLoader.
2. Clone or copy this repository into the `ModSources` location above.
3. Open tModLoader.
4. Go to **Workshop → Develop Mods**.
5. Select `TerraTCGNaturiumAddOn` and choose **Build + Reload**.
6. Enable TerraTCG when testing the add-on. Enable Naturium Mod as well to test its optional cross-mod features.

The repository contains the mod source, localization, and assets. It is not intended to be extracted into the game's `Mods` folder as a finished `.tmod` file.

## Repository layout

* `Common/` — shared systems, TerraTCG integration, deck lists, recipes, and Fusion/Xyz book logic.
* `Content/` — card, item, command, and gore definitions.
* `Assets/` — card art, item textures, and other mod textures.
* `Localization/` — localized names and text.
* `build.txt` — tModLoader mod metadata and dependency declarations.
* `description.txt` — short in-game mod description.
* `CARDLISTS.md` — card-pack and structure-deck reference lists.

## Reporting issues

* For bugs in the source or development issues, open a GitHub Issue and include your tModLoader version, the add-on version, steps to reproduce, and relevant log errors.
* For player feedback, suggestions, and questions about the released mod, use the Steam Workshop discussion/comments.

## Steam Workshop

The Steam Workshop page is the authoritative place for the complete player-facing description, screenshots, release notes, and installation guidance. This README is intentionally a short overview of the source repository.

