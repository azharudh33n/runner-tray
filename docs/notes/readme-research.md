# README research

Date: 29 November 2026. Purpose: choose the structure of the RunnerTray 1.3 README.

## READMEs read

| Project | Lines | Top of the page | Badges | Install | Features | Reference material |
|---|---|---|---|---|---|---|
| Gitify (gitify-app/gitify) | 120 | Name, one-line tagline, social image | 12: CI, release, coverage, downloads, license, Homebrew | Links to website and releases | 6 short bullets, then a support table per forge | FAQ is a link to the website |
| CCMenu 2 (ccmenu/ccmenu2) | 50 | Build badge, name, one sentence | 1 | App Store first, then GitHub releases | None: "see ccmenu.org" | Website |
| PowerToys (microsoft/PowerToys) | 121 | Centered hero image, links row | 0 at the top | Requirements, then 4 ways (GitHub, Store, winget, other) | Table of utilities, each a link to its doc page | Microsoft Learn docs |
| Velopack (velopack/velopack) | 63 | Centered logo, one-line tagline | 5: NuGet, Discord, build, coverage, license | Link to docs | 8 bullets | Docs site |
| Files (files-community/Files) | 51 | Hero image, 4 badges | 4: website, CI, translation, Discord | Store and classic installer badges | None in the README | Website, screenshots at the end |
| ShareX (ShareX/ShareX) | 179 | Banner, 6 badges, screenshot | 6: build, license, release, downloads, Discord, X | Download section near the end | "Why ShareX?" then long grouped lists | Links and documents sections |
| Ghostty (ghostty-org/ghostty) | 230 | Logo, tagline, link row (About, Download, Docs, Contributing) | 0 | Link to website | "About" paragraph | Docs site; README keeps roadmap and status |
| LocalSend (localsend/localsend) | 335 | Name, 3 badges, tagline | 3: CI, translations, packaging | Long table per platform | "About", screenshots | Setup, CLI, building and troubleshooting in the README |

Guides read: makeareadme.com (name, description, badges, visuals, installation, usage, support,
roadmap, contributing, authors, license, project status) and matiassingers/awesome-readme (the
examples it praises share: logo, short description, a few useful badges, a screenshot or GIF,
simple install steps, a feature list, and links to longer docs).

## Common pattern

1. Logo or name, then one sentence that says what the app does and for whom.
2. A small row of badges that answer "is it alive and can I use it": release, downloads, build,
   license, platform. Social and chat badges only when the project has those channels.
3. One hero image near the top. Desktop apps show the real window.
4. A short "why" or feature list (6 to 12 bullets), grouped when there are many.
5. Install near the top, with every channel and the system requirements.
6. Long reference material lives elsewhere: a docs site or a docs folder. The README links to it.
7. Contributing, license and trademarks at the end.

The best READMEs stay between 50 and 230 lines. The longest one (LocalSend, 335 lines) is the
hardest to scan, because it keeps setup and build reference in the README.

## What to copy for RunnerTray

- From PowerToys: requirements first in Install, every install channel, and features that link to
  their reference section.
- From Gitify: one-line value proposition under the name, and a short FAQ.
- From ShareX: a short "Why" section before the feature list.
- From Ghostty: a link row under the tagline (Download, User guide, Website, Changelog).
- From Files: screenshots grouped near the end.
- Do not copy: emoji headings (Gitify, PowerToys), long badge walls, and reference tables in the
  README (the 1.3.0-beta README was 562 lines).

Decision: README of about 200 lines; all reference sections move to `docs/USER-GUIDE.md`.
