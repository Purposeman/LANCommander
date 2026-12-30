# Launcher release notes

Each release of the launcher has its own markdown file here, named for the release without a
prerelease label: `2.3.0.md`. The files are embedded in the launcher, which shows the notes for every
release newer than the one it updated from in its "What's New" dialog.

- Write the file for the upcoming release as changes land. Release candidates of 2.3.0 show
  `2.3.0.md`, so the notes can grow through the release candidates.
- Write for players, not developers. The dialog already shows the version as a heading, so start
  with the content.
- These are the launcher's notes only. The server keeps its own in `LANCommander.Server/ReleaseNotes`,
  and the full release notes live on https://lancommander.app.

Example `2.3.0.md`:

```markdown
### New

- The launcher updates itself from your server. A badge beside your profile shows when an update
  is available.

### Fixed

- Games with Japanese file names install correctly.
```

## The Kaktus fork

The fork's launchers update from an unchanged 2.2.1 server. That server only lists launcher files with
its own version in the name, and only offers versions newer than the launcher's, so:

- Build with version `2.99.N` for fork version `1.0.N` (`KaktusVersion`), and name the notes `2.99.N.md`.
  Being 2.99 also keeps an official 2.x release from replacing the fork.
- Put `LANCommander.Launcher-Linux-x64-v2.99.N+v2.2.1.AppImage` and
  `LANCommander.Launcher-Windows-x64-v2.99.N+v2.2.1.zip` in the server's `Launcher` storage folder.
  The part after `+` is the server's version and doesn't count when versions are compared.
