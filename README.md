# Hunter Resurgence: play theHunter Classic after the shutdown

**Hunter Resurgence is a free, open-source community server that lets you keep playing theHunter Classic, on all 12 reserves and with your old profile, after its official servers closed on November 11, 2026.**

**[Play now](docs/guide.md)** · **[Discord](https://discord.gg/bRHPJ474Ce)** · **[Website](https://hunter-resurgence.com)** · **[Download](https://github.com/yinyin99/hunter-resurgence/releases/latest)**

[![ci](https://github.com/yinyin99/hunter-resurgence/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/yinyin99/hunter-resurgence/actions/workflows/ci.yml) [![release](https://img.shields.io/github/v/release/yinyin99/hunter-resurgence)](https://github.com/yinyin99/hunter-resurgence/releases/latest) [![license](https://img.shields.io/github/license/yinyin99/hunter-resurgence)](LICENSE)

Also searched as theHunter (2009), the Hunter Classic, theHunter private server.

## Status

**Online since 2026-11-12, still early.** You can hunt alone or with others on the community server today, [for free](#is-it-free). You need Windows 10 or 11, Steam and your own copy of the game: this project contains no game files.

## Open source, so it can't shut down again

- All the code (server, launcher, website) is in this repository, under the [GNU AGPL-3.0](LICENSE).
- If this server ever stops, anyone can run their own from this code. Offline play on your own PC is planned.
- Every copy and fork must stay open source.

![The launcher](docs/img/launcher.png)

*Placeholder pictures and sample data: the repository holds no game pictures.*

## How to play

1. Download `HunterResurgence-win-Setup.exe` from the [latest release](https://github.com/yinyin99/hunter-resurgence/releases/latest) and run it. Windows may say "Windows protected your PC": choose **More info**, then **Run anyway** (the exe is not code-signed).
2. The Setup starts the launcher. There is nothing to set up: it connects the game directly. Only if that cannot be used on your PC does it ask to set up the old connection; then answer **Yes** to Windows' two questions. It also offers to take over Steam's **Play** button (it asks again, at most once a day, until you accept or tick **Don't ask again**). Accept, and **Play** in Steam opens the launcher from then on; until then **Play** opens the game's own launcher, which cannot connect, so start ours from its Start menu shortcut or the website's **Hunt now**.
3. Sign in with Steam, pick a reserve, a start and the time of day, and press **Start Game**. The first time, choose **Allow** when Windows Firewall asks about the game. Keep the launcher open while you play: closing it closes the game, and it tells you what went wrong when a start fails (with the old connection setup it also carries the game's connection).

The game's files are never changed; Settings, **Remove the setup** undoes everything. Step by step, with fixes for common problems: [the player guide](docs/guide.md).

## What works today

| Works now | Not yet |
|---|---|
| Sign in with Steam: one account for the launcher, website and game | Offline / LAN play on your own PC |
| Hunt on all 12 reserves; pick the start on a map and the time of day | Competitions and antler boards |
| Multiplayer: host a game or join one from the launcher's list (2 to 8 hunters, friends only or open, optional password); show only games in your language; ban a hunter from your games | Full in-game map tiles |
| Every species licensed for every player, for now | |
| A free start kit (two weapons, ammunition, binoculars); the free ammunition and the free water bottle are refilled at every hunt start; ammunition is unlimited | |
| Kills, harvest, score sheets, gold and XP | |
| Leaderboards by season: score and range per species, Hall of Fame, personal bests; a Hunting statistics board with server-wide figures per reserve and species (gm$ per hour, per harvest; no player is named) | |
| Tutorial for new players | |
| Store: buy with em$ and gm$, in the game and on the website; a page per item; it shows what you already own; sell an unused item back for 40 % of what you paid; sales and daily deals the operator sets ([how](docs/server.md#store-sales)) | |
| Loadouts, saved and chosen at launch | |
| Placed items, bait sites you can refill, pick-ups and stack transfers | |
| Skills, statistics, achievements, ranks, milestones and personal bests | |
| HunterScore and minigame boards | |
| Lodges you can edit, taxidermy and trophies, gallery, dogs and their level rewards; Game Management on the website and launcher: rename and lock your lodges, refill your bait sites ([how](docs/website.md#game-management)) | |
| Avatars and profile header pictures you can choose | |
| Friends and friend requests, messages (read only), wallet history | |
| Player profiles with hunt history and score sheets, in the game and on the website (for signed-in players) | |
| Halloween 2026 event on its 5 reserves while the operator runs it, with its panel, one personal mission and its community campaign (the operator gives the prizes after it ends), on or off per player in Settings and on the hunt start screen (its community missions are not in yet) | |
| Get your old profile back ([below](#get-your-old-profile-back)); change your name (with a cooldown); delete your data | |
| Launcher that installs and updates itself; Steam's Play button opens it; Game settings for the game's language, units and display mode, and for how the website and launcher pages show dates and times; Report a problem builds a diagnostics zip you can save or send to the operator | |
| Website and launcher in 19 languages | |
| Referral codes with reward levels the operator sets; link your Discord account for roles and a one-time reward | |
| More rewards for a while when the operator sets it: harvest bonus periods (for example ×1.25 weeks or ×2 weekends, [how](docs/server.md#harvest-gm-bonus)) and mission reward bonuses: more gm$ and em$ for missions, more gm$ for daily missions ([how](docs/server.md#mission-reward-bonus)) | |
| News on the website and in the launcher, written by the operator on the server ([how](docs/server.md#news)); the number of hunters and games online in the menu bar; a banner and, in the game, a warning 30, 10, 5 and 1 minutes before a planned downtime, so you can finish your hunt ([how](docs/server.md#planned-downtime)) | |
| A Donate page (Ko-fi or crypto) to support the operator personally, once you have played some hours here: optional, and it gives nothing in the game ([how](docs/website.md#donate)) | |

Missions, daily missions and challenges are in. The server can't judge some mission objectives yet; those can't be finished until it can.

## Get your old profile back

Sign in on [the website](https://hunter-resurgence.com/restore) with the Steam account you play with, then:

- **No backup?** Look up your old in-game name. If your profile is found, claim it: it brings back your items, skills, achievements, trophies, lodges, loadouts, missions and statistics, but not your wallet. Players with over 500 HunterScore are the most likely to be found. One claim per account. Very high scores (10,000 or more) are checked by the operator first.
- **Have a backup zip?** Upload it. The operator (the person who runs the server) checks it by hand; a backup made in "My account" mode also brings back your wallet.

Either way works even if you already hunted on the community server: hunts, kills and photos made here stay. Details: [the player guide](docs/guide.md#3-claim-your-old-profile-or-send-your-backup).

## Roadmap

Planned, with no dates:

- Halloween 2026 community missions
- Competitions
- The remaining in-game pages (map tiles)
- Offline / LAN play

## Get involved

The best way to help:

1. **[Join the Discord](https://discord.gg/bRHPJ474Ce).**
2. **Play** on the community server.
3. **Give feedback on Discord**: what works, what breaks, what is missing.
4. **Share it**: tell other hunters, on Reddit, Steam forums, your group.

Native speakers can also check the translations (backup tool: [how](docs/backup.md#languages); launcher and website: [how](docs/launcher.md#languages)) with an issue or a pull request. Code: [CONTRIBUTING.md](CONTRIBUTING.md).

## FAQ

### Is theHunter Classic still playable?

Yes. The official servers closed on November 11, 2026, and the game needs a server even for a single-player hunt. Hunter Resurgence is that server: install the launcher and [play](#how-to-play).

### Is it free?

Yes, it's free to play. A donation to the operator is optional and gives nothing in the game ([Donate](docs/website.md#donate)).

### Do I need to buy licenses?

No. Every species is licensed for every player for now. Licenses may come back later, bought with in-game money only.

### Do I need to own the game?

Yes, on Steam. This repository contains no game files or game data.

### Is it safe? Does it change my game?

The game's files are never changed. When the launcher starts the game, it changes the game's server name in memory, so the game connects directly to the community server; nothing on disk changes. The old connection setup, Windows hosts file entries and a local certificate good only for the game's server names, is still used as a fallback until you remove it with Settings, **Remove the setup**. The source is here for anyone to read. What it changes: [docs/launcher.md](docs/launcher.md#direct-connection).

### Can I get my old profile back?

Often, yes: by your old in-game name or from a backup zip. See [Get your old profile back](#get-your-old-profile-back).

### Can I hunt with friends?

Yes. In the launcher, host a game (friends only or open, 2 to 8 hunters, optional password) or join one from the games list. The hunters' games connect to each other; a punch-through server helps players behind a home router, but some strict routers can still fail. Friends, messages and profiles work too.

### What if this server shuts down too?

The code is open source: anyone can run it. See [Open source](#open-source-so-it-cant-shut-down-again).

### Is this official?

No. It is an unofficial fan project, see the [disclaimer](#disclaimer-and-license).

## Backup tool (archived)

> [!WARNING]
> **The backup tool no longer works.** It saved a profile from the official servers, which closed on 2026-11-11. Backup zips it made before then can still be [restored](#get-your-old-profile-back).

It was a small Windows app that saved a player's profile (statistics, inventory, trophies, hunt history and more) as a zip on their PC. It is no longer published: new releases carry no zip, and a copy from an older release only works against the official servers, which are closed (it stops at once on the community server). Its source stays here. What it saved, and how to check a download: [docs/backup.md](docs/backup.md).

## For contributors

Build, test, the repository's rules and releases: [CONTRIBUTING.md](CONTRIBUTING.md). The project's words: [GLOSSARY.md](GLOSSARY.md). AI coding agents start at [AGENTS.md](AGENTS.md).

One document per part:

- [docs/guide.md](docs/guide.md): the player guide, from your old profile to playing on the community server.
- [docs/backup.md](docs/backup.md): the backup tool.
- [docs/launcher.md](docs/launcher.md): the launcher and its player kit.
- [docs/website.md](docs/website.md): the website and the shared UI library.
- [docs/restore.md](docs/restore.md): the restore library.
- [docs/server.md](docs/server.md): the server (local and community), including multiplayer.
- [docs/mission-cases.md](docs/mission-cases.md): the cases that test how the server reads mission objectives.
- [docs/deploy.md](docs/deploy.md): the community server and the website in containers, the punch-through server, and deploys.
- [docs/images.md](docs/images.md): the picture slots of the website and launcher (the repository holds no game pictures).
- [docs/adr/](docs/adr/): the decisions behind how the server and the website work, one short record each.
- [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md): the third-party fonts, icons, flags and libraries bundled in the website, launcher, backup tool and server, and their licences.

## Disclaimer and license

Unofficial fan project. Not affiliated with, endorsed by or connected to the developer or publisher of theHunter Classic. theHunter Classic is a trademark of its respective owner. This repository contains no game files or game data; you need your own copy of the game.

Copyright (C) 2026 the Hunter Resurgence project, [yinyin99](https://github.com/yinyin99). Licensed under the [GNU AGPL-3.0](LICENSE): copies and modified versions keep this notice.

Additional term under section 7(b) of the AGPL-3.0: copies and modified versions of the website and the launcher must keep the attribution "Hunter Resurgence © yinyin99", linked to https://github.com/yinyin99/hunter-resurgence, in the footer where this project shows it (or, if the footer is removed, as visibly in the program's legal notices).
