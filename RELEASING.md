# Release Standard

Network Switcher Widget uses **Semantic Versioning** (`MAJOR.MINOR.PATCH`) and
publishes every release from this repository through GitHub Releases.

## 1. Choose the version

| Kind of change | Bump | Example |
| --- | --- | --- |
| Bug fix, translation fix, small UI tweak | PATCH | `1.1.0` → `1.1.1` |
| New feature, backwards compatible | MINOR | `1.1.1` → `1.2.0` |
| Breaking change / behaviour change users must adapt to | MAJOR | `1.2.0` → `2.0.0` |

Rules:

- Tag format is always `vX.Y.Z` (for example `v1.2.0`).
- Never reuse or move a published tag.
- The version lives in **one source of truth**: `<Version>` in
  `WidgetNetworkSwitcher.csproj`. CI passes it to `installer.iss` with
  `/DMyAppVersion=X.Y.Z`.
- Release asset name is fixed: `NetworkSwitcherWidget-Setup-X.Y.Z.exe`.
- Release notes must briefly describe user-visible changes.

## 2. Publish a release (recommended)

Before running the script, add an entry to [CHANGELOG.md](CHANGELOG.md) and update the
version badge at the top of [README.md](README.md). Commit and push your development
changes first, with a clean working tree, then run:

```powershell
.\release.ps1 1.2.0
```

The script:

1. updates `<Version>` in `WidgetNetworkSwitcher.csproj`;
2. updates the local default `MyAppVersion` in `installer.iss`;
3. commits `Release v1.2.0`;
4. creates an annotated tag `v1.2.0`;
5. pushes the branch and the tag.

Pushing the tag triggers `.github/workflows/release.yml`, which:

1. publishes the self-contained single-file app;
2. builds the Inno Setup installer;
3. creates the GitHub Release for the tag and uploads the installer.

You can also start a build manually from **Actions → Release → Run workflow**.

## 3. Manual release (fallback)

```powershell
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:Version=1.2.0 -o publish

& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DMyAppVersion=1.2.0 installer.iss
```

Upload `installer\NetworkSwitcherWidget-Setup-1.2.0.exe` to the GitHub Release
whose tag is `v1.2.0`.

## 4. How clients receive the update

The widget calls:

```
GET https://api.github.com/repos/mkerieba/NetworkSwitcherWidget/releases/latest
```

- Checks run at launch and every 6 hours.
- The running build's assembly version is compared with the tag version.
- A newer version shows the in-app update banner.
- **Update** downloads the `Setup` asset and runs it with
  `/VERYSILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS`, so the widget upgrades
  and restarts by itself.
- If the release has no `.exe` asset, the button opens the release page instead.

## 5. Pre-release checklist

- [ ] `dotnet build -c Release` succeeds with no warnings.
- [ ] App launches and the version shown by the updater matches the tag.
- [ ] `CHANGELOG.md` and the README version badge are updated.
- [ ] `installer.iss` still installs to `{commonpf}\NetworkSwitcherWidget`.
- [ ] Version follows SemVer and the tag is `vX.Y.Z`.
- [ ] Release contains exactly one `NetworkSwitcherWidget-Setup-X.Y.Z.exe`.
- [ ] Release notes are user-facing and understandable.

---

## بالعربية

- يتبع التطبيق **Semantic Versioning**: `MAJOR.MINOR.PATCH`.
- رقم الإصدار الوحيد المعتمد هو `<Version>` داخل `WidgetNetworkSwitcher.csproj`.
- كل إصدار يُوسم بـ `vX.Y.Z` ويُرفع معه ملف
  `NetworkSwitcherWidget-Setup-X.Y.Z.exe` في GitHub Releases.
- لنشر إصدار جديد بعد تثبيت التعديلات:

```powershell
.\release.ps1 1.2.0
```

- سيقوم GitHub Actions ببناء التطبيق والمثبّت ونشر الإصدار تلقائياً.
- التطبيق يفحص آخر إصدار عند التشغيل وكل 6 ساعات، ويظهر زر تحديث عند توفر
  إصدار أحدث، ثم ينزّل المثبّت ويشغّله بصمت ويعيد تشغيل نفسه.
