# Mediateca

[![CI](https://img.shields.io/github/actions/workflow/status/LightYagamiDeveloper/mediateca-oss/ci.yml?branch=main&style=flat-square&label=CI)](https://github.com/LightYagamiDeveloper/mediateca-oss/actions/workflows/ci.yml)
[![CodeQL](https://img.shields.io/github/actions/workflow/status/LightYagamiDeveloper/mediateca-oss/codeql.yml?branch=main&style=flat-square&label=CodeQL)](https://github.com/LightYagamiDeveloper/mediateca-oss/actions/workflows/codeql.yml)
[![.NET](https://img.shields.io/badge/.NET-11.0-512BD4?style=flat-square&logo=dotnet)](https://learn.microsoft.com/dotnet/core/whats-new/dotnet-11/overview) ![Linguaggio](https://img.shields.io/badge/Linguaggio-C%23-512BD4)
[![Licenza](https://img.shields.io/badge/licenza-AGPL--3.0--or--later-3f4f74?style=flat-square)](LICENSE)

Reimplementazione indipendente e scritta a mano dell'applicazione desktop
italiana **Teledisk 1.7** (originale proprietario, Python/PyQt5): catalogo di una
libreria media ospitata su Telegram, con database locale, server HTTP/WebDAV,
streaming, bot Telegram e backup.

Il progetto è in .NET 11 con licenza **AGPL-3.0-or-later** e **non è affiliato a
teledisk.net** né supportato dagli autori dell'originale.

## Indice

- [Stato dell'implementazione](#stato-dellimplementazione)
- [Requisiti](#requisiti)
- [Installazione e uso](#installazione-e-uso)
- [Architettura](#architettura)
- [Compilazione e test](#compilazione-e-test)
- [Struttura](#struttura)
- [Sicurezza](#sicurezza)
- [Contribuire e licenza](#contribuire-e-licenza)
- [Crediti](#crediti)

## Stato dell'implementazione

| Ambito | Stato |
| --- | --- |
| Percorsi, impostazioni JSON, cifratura segreti | pronto |
| Database SQLite con migrazioni versionate e controllo di integrità | pronto |
| Catalogo media e canali, ricerca, statistiche | pronto |
| Import di una cartella locale nel catalogo | pronto |
| Server HTTP: API JSON, WebDAV, streaming Range | pronto |
| Code di trasferimento con worker di download | pronto |
| Bot Telegram: polling, comandi, MiniApp, Stars | pronto |
| Client MTProto (login, canali, download) | pronto, da verificare |
| Interfaccia Avalonia 12 (catalogo, impostazioni, log) | pronto |
| Scraper TMDB e MusicBrainz, lettura NFO, copertine locali | pronto |
| Backup compresso con ritenzione | pronto |
| `MediatecaSettings.Validate()` e `JsonSettingsStore.LoadStrict()` | pronto |
| Pool di bot e upload MTproto | in libreria, non ancora collegati alla coda |
| `.strm`, radar intro, FUSE, Tidal, pacchetto | mancanti |

Confronto dettagliato con l'originale: [docs/PARITA.md](docs/PARITA.md).
Architettura: [ARCHITECTURE.md](ARCHITECTURE.md). Priorità: [ROADMAP.md](ROADMAP.md).

## Requisiti

- .NET SDK 11 (`TargetFramework` `net11.0` in `Directory.Build.props`).
- Windows, Linux o macOS per CLI e server; l'interfaccia Avalonia è
  multipiattaforma.

## Installazione e uso

```sh
dotnet restore Mediateca.slnx
dotnet build Mediateca.slnx -c Release

# interfaccia desktop (Avalonia)
dotnet run --project src/Mediateca.Ui/Mediateca.Ui.csproj

# CLI
dotnet run --project src/Mediateca.Cli/Mediateca.Cli.csproj -- doctor
```

Comandi della CLI (`mediateca --help`): `doctor` (report ambiente), `db` (crea o
aggiorna il database), `settings [show|set|password]`, `scan <directory>`
(cataloga una cartella locale), `backup [--keep N] [--drive]` (zip della
cartella dati, opzionalmente su Google Drive), `serve [--port N] [--bind A]`
(server HTTP/WebDAV). Variabili d'ambiente lette dal programma: vedi
[.env.example](.env.example) (`MEDIATECA_HOME`, `MEDIATECA_BIND`, `MEDIATECA_PORT`,
`MEDIATECA_API_TOKEN`, token Telegram, chiave TMDB, credenziali Google Drive).

## Architettura

| Progetto | Responsabilità |
| --- | --- |
| `Mediateca.Core` | Dominio, percorsi, impostazioni, cifratura |
| `Mediateca.Data` | SQLite: migrazioni, catalogo, code, import |
| `Mediateca.Media` | Analisi nomi, NFO, copertine, scraper TMDB/MusicBrainz |
| `Mediateca.Backup` | Backup compressi con ritenzione |
| `Mediateca.Server` | API JSON, WebDAV, streaming Range, code |
| `Mediateca.Telegram` / `Mediateca.Mtproto` | Bot e client MTProto |
| `Mediateca.Ui` | Client Avalonia 12 |
| `Mediateca.Cli` | Comandi a riga di comando |

## Compilazione e test

```sh
dotnet restore
dotnet build Mediateca.slnx -c Release
dotnet test Mediateca.slnx -c Release
dotnet list Mediateca.slnx package --vulnerable --include-transitive
```

Build e test attuali: zero errori e zero avvisi, 172 test superati (149 core e
23 UI). Dettagli su come riprodurre i job Windows e Linux in
[docs/TESTING.md](docs/TESTING.md).

## Struttura

```
src/Mediateca.Core/      dominio, percorsi, impostazioni, cifratura
src/Mediateca.Data/      SQLite: migrazioni, catalogo, code, import
src/Mediateca.Media/     nomi file, NFO, copertine, scraper TMDB/MusicBrainz
src/Mediateca.Backup/    backup compressi con ritenzione
src/Mediateca.Server/    API JSON, WebDAV, streaming Range
src/Mediateca.Telegram/  bot Telegram
src/Mediateca.Mtproto/   client MTProto
src/Mediateca.Ui/        interfaccia Avalonia
src/Mediateca.Cli/       comandi a riga di comando
tests/                   Mediateca.Tests (core) e Mediateca.Ui.Tests
docs/                    architettura, parità, test, ADR
tools/                   smoke.ps1
```

## Sicurezza

- Bind predefinito su `127.0.0.1`; esporre il server richiede una scelta
  esplicita e un termine TLS davanti (il Basic WebDAV viaggia in chiaro).
- Segreti cifrati con la protezione dati dell'utente, mai scritti in chiaro nel
  repository; token API letto da variabile d'ambiente.
- `LoadStrict()` e `SaveValidated()` evitano di persistere o accettare impostazioni
  non valide; gli errori di lettura conservano l'eccezione originale.
- Dettagli e segnalazioni private: [SECURITY.md](SECURITY.md).

## Contribuire e licenza

Regole in [CONTRIBUTING.md](CONTRIBUTING.md), codice di condotta in
[CODE_OF_CONDUCT.md](CODE_OF_CONDUCT.md), modifiche in
[CHANGELOG.md](CHANGELOG.md). Licenza AGPL-3.0-or-later, testo in
[LICENSE](LICENSE); dipendenze in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Crediti

Reimplementazione indipendente di Teledisk 1.7 (<https://teledisk.net>),
applicazione originale proprietaria; nessuna affiliazione né supporto da parte
degli autori dell'originale. Ringraziamenti al software libero usato in
[ACKNOWLEDGMENTS.md](ACKNOWLEDGMENTS.md).
