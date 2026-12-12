# TeXBB for Linux

An independent .NET 10 / Avalonia desktop alpha, targeting Debian 13 and
Ubuntu 24.04 LTS on x86-64 with X11 or XWayland. All Linux source, dependencies, tests, documentation,
and generated artifacts stay inside this directory. Windows and Android sources
outside it are read-only references.

## Available in this alpha

- Open, edit, and save Markdown, LaTeX, Typst, and BibTeX documents in the existing
  `current/` and `reference/` workspace layout. Unsaved buffers survive document
  switches, including their individual Undo/Redo history; recovery drafts, history snapshots, and external-change detection
  protect edits.
- Markdown preview with bundled offline MathJax 2.7.9, custom macros, tables,
  local images, and light/dark themes. The preview keeps your reading position
  when the document refreshes or you switch between open source tabs.
- **Contents** jumps to headings in Markdown, LaTeX and Typst. Use
  `Ctrl+Shift+F` to search workspace documents and unsaved tabs, `Ctrl+F` for
  the current document, and `Ctrl+/` to toggle line comments in these three formats.
  Workspace search returns up to 1,000 matching lines and skips disk files over 16 MiB.
- Manual LaTeX/Typst PDF builds using installed compilers; PDF page preview using
  Poppler, build logs, and cancellation. Open PDF files in separate preview
  tabs, enter a page number, zoom or fit the page. Each workspace remembers
  the page and zoom for each PDF.
- Initial window placement accounts for monitor offsets, scaling and available
  desktop space. The document list starts collapsed on narrow screens.
- Blackboard drawing with Undo/Redo, a stroke eraser, pen colors/widths, board opening and PNG export. Existing stroke-only
  Windows drawing boards can be read; unsupported board features are protected
  from overwriting.
- Workspace selection, editor search, font size, tool discovery, and a clickable
  status path that opens the document's folder.

- Windows-style mode navigation, open document tabs, a collapsible document list,
  syntax highlighting, Save As/reload, and grouped settings. The free Linux edition
  focuses on core editing and drawing; advanced Windows Tools features are not included.

## Download and install

One Linux x86-64 `.deb` targets both Debian 13 and Ubuntu 24.04 LTS through
[GitHub Releases](https://github.com/TeXBB/texbb-linux/releases). This is an alpha;
Windows and Android versions are independent. The homepage offers a download
button and a one-line installer once the matching public release is available:

```bash
bash -c 'installer=$(curl -fsSL https://texbb.kiyuobjung.com/install.sh) && bash -c "$installer"'
```

The installer verifies the package checksum and identity, then uses APT to
install native dependencies and add TeXBB to your app menu. It does not bundle
LaTeX, Typst or Pandoc. See [release and installation details](docs/releases.md)
for updates, removal, supported systems and the verification procedure.
Debian 13 GUI installation and execution are pending independent verification;
see the [Debian 13 checklist](docs/debian13-verification.md).

## Build and run

With .NET SDK 10.0.403 available, from the repository root on Linux:

```bash
bash scripts/build.sh
bash scripts/test.sh
bash scripts/run.sh
bash scripts/package-deb.sh
```

The scripts put build results, caches, test fixtures, and packages under ignored
`.codex-*` directories. The published app includes .NET, while GTK/WebKit,
Poppler, and document compilers remain external dependencies. Pandoc is optional.
See [Linux setup](docs/linux-setup.md) for native dependencies and package details.

Windows development and cross-compilation:

```powershell
./scripts/build.ps1
./scripts/test.ps1 -IncludeUi
./scripts/build.ps1 -PublishLinux
```

`bootstrap-dotnet.ps1` installs a checksum-verified Windows SDK into
`.codex-tools/dotnet/` when a local development SDK is needed. The PowerShell
scripts select this SDK before the one on `PATH`.

## Verification boundary and remaining work

This is a first functional alpha, not feature parity with the Windows version.
Cross-compilation and headless UI checks do not establish actual Linux GUI,
Korean IME composition, WebKit rendering, clipboard, or package installation.
Those checks need a Linux graphical session. See
[verification](docs/verification.md) for the recorded evidence and remaining
runtime checks.

The next porting stages include the complete References browser/import workflow,
automatic compilation, PDF search/zoom/source synchronization, image/text drawing
objects, complete backup restoration, mobile pairing, and desktop integration.
The current History button creates a snapshot; a history browser is not yet
implemented. Windows and Android versions and release numbers are unchanged.

Implementation notes: [Markdown preview](docs/preview-port.md),
[drawing compatibility](docs/drawing-port.md).
