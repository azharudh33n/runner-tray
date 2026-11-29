# Translating RunnerTray

RunnerTray speaks English, German (Deutsch), Spanish (Español), French (Français) and Japanese (日本語).
By default it uses the Windows display language. Choose another one in **Settings > General > Language**;
it applies when RunnerTray starts again. A Windows language without a translation shows English.

**The German, Spanish, French and Japanese texts are machine translations.** They were checked for meaning,
length and consistency, but not by native speakers. If a text is wrong, unclear or sounds unnatural, please
correct it: open a pull request or an issue. Small fixes are very welcome.

## Where the texts are

| File | What it holds |
|---|---|
| `src/RunnerTray/Strings.resx` | English text of the app: panel, tray menu, Settings, dialogs, banners, notifications |
| `src/RunnerTray/Strings.LANGUAGE.resx` | The same keys in one language, for example `Strings.de.resx` |
| `src/RunnerTray.Core/Strings.resx` | English text that the logic makes: runner health alerts, run and pull request notifications, access problems, the status line, the team screen, settings import |
| `src/RunnerTray.Core/Strings.LANGUAGE.resx` | The same keys in one language |

The build makes a `Strings` class from each `Strings.resx` (strongly typed: `Strings.HealthTitleOffline`) and a
satellite assembly for each language (`de\RunnerTray.resources.dll`). Code formats a text with
`Lang.Format(Strings.Key, value)` and a count with `Lang.Plural(count, Strings.KeyOne, Strings.KeyOther)`.

These stay in English on purpose: the log, the Diagnostics report, `config.json` names, the CCTray feed,
the demo data, and names from GitHub (permissions such as `Actions: read`, event names, `GITHUB_TOKEN`).

## Rules for a text

- Keep every placeholder: `{0}`, `{1:HH:mm}`. You can change their order in the sentence.
- Keep exactly one access key (`&`) where the English text has one, on a letter that is easy to reach.
  Japanese puts it in brackets after the text: `設定(&E)…`. The other languages underline a letter of a
  word, never `(&X)`.
- Two texts in the same window, tab or menu must not use the same letter. The groups are listed in
  `tests/RunnerTray.Tests/AccessKeyTests.cs`; add a new text to its group there.
- Plural texts come in pairs: `KeyOne` and `KeyOther`. `{0}` is the count. Japanese uses the same text in both.
- Write short, plain sentences, as in the English text. Settings must fit in 700 pixels: a much longer text
  can push the window over. The UI test `Settings_fit_in_a_longer_language_with_no_clipped_text` checks this.
- Keep the comment `Machine translation` at the top of a file until a native speaker has checked it all.

## Glossary

GitHub's own words stay as GitHub uses them. Use the same word for the same thing everywhere.

| English | Deutsch | Español | Français | 日本語 |
|---|---|---|---|---|
| run (workflow run) | Ausführung | ejecución | exécution | 実行 |
| workflow | Workflow | flujo de trabajo | workflow | ワークフロー |
| job | Job | trabajo | job | ジョブ |
| runner, self-hosted runner | Runner, selbstgehosteter Runner | runner, runner autohospedado | runner, runner auto-hébergé | ランナー、セルフホステッド ランナー |
| pull request | Pull Request | pull request | pull request | pull request |
| check (of a pull request) | Check | comprobación | vérification | チェック |
| repository | Repository | repositorio | dépôt | リポジトリ |
| branch | Branch | rama | branche | ブランチ |
| organization | Organisation | organización | organisation | Organization |
| owner | Besitzer | propietario | propriétaire | オーナー |
| token, personal access token | Token, persönliches Zugriffstoken | token, token de acceso personal | jeton, jeton d’accès personnel | トークン、個人用アクセス トークン |
| sign in, sign out | anmelden, abmelden | iniciar sesión, cerrar sesión | se connecter, se déconnecter | サインイン、サインアウト |
| panel | Panel | panel | panneau | パネル |
| tray menu | Infobereichsmenü | menú de la bandeja | menu de la zone de notification | トレイ メニュー |
| Settings | Einstellungen | Configuración | Paramètres | 設定 |
| notification | Benachrichtigung | notificación | notification | 通知 |
| mute | stummschalten | silenciar | mettre en sourdine | ミュート |
| passed, failed | erfolgreich, fehlgeschlagen | correcto, con errores | réussi, échec | 成功、失敗 |
| running, queued | läuft, in Warteschlange | en curso, en cola | en cours, en file d’attente | 実行中、キュー待ち |
| team screen | Teamanzeige | pantalla de equipo | affichage d’équipe | チーム画面 |
| Start with Windows | Mit Windows starten | Iniciar con Windows | Démarrer avec Windows | Windows と同時に起動 |

Tone: German and French use the polite form (*Sie*, *vous*); Spanish uses *tú*, as Windows does; Japanese uses
です/ます.

## Fix a translation

1. Find the English text in `Strings.resx` (Core or app) and note its key.
2. Change the `<value>` of the same key in `Strings.LANGUAGE.resx`.
3. Run `dotnet test tests/RunnerTray.Tests -c Release`. `TranslationTests` checks keys, placeholders and access keys.
4. Look at it: `RunnerTray.exe --demo --lang de`, or render the panel and Settings with
   `RunnerTray.exe --screenshot out --lang de` (`popup-de.png`, `settings-de.png`).

## Add a language

1. Copy `Strings.de.resx` to `Strings.LANGUAGE.resx` in both `src/RunnerTray` and `src/RunnerTray.Core`
   (for example `Strings.it.resx`) and translate every `<value>`.
2. Add the language to `Lang.Languages` and its own name to `Lang.NativeName` in `src/RunnerTray.Core/Lang.cs`.
3. Add it to `TranslationTests.Translations` and, if its plural rule is not "1 is one", to `Lang.IsOne`.
4. Run the unit tests and the UI tests, and check Settings on every tab with `--test-ui settings --lang LANGUAGE`.

## Pseudo-localization

`--lang qps-ploc` (or `"language": "qps-ploc"` in `config.json`) shows English made 40 % longer, with accents
and brackets: `[Šéţţîñĝš ···]`. Text that stays plain English is not in a resource file yet, and text cut at
the end shows a missing `]`. The UI tests open the panel and every Settings tab in German and in
pseudo-localization, check that Settings stays within 700 pixels, that no label, button, check box or list item
is cut (the app compares each control's preferred size with its size), and that Axe.Windows finds no errors.
