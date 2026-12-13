# Network Switcher Widget

A floating, always-on-top Windows widget that shows live network information and lets you switch between gateways in one click.

> **بالعربية:** أداة عائمة دائمة الظهور على سطح المكتب تعرض معلومات الشبكة الحيّة وتتيح تبديل البوابة بنقرة واحدة، مع رسوم بيانية للسرعة، وعنوان IP العام، وتحديث تلقائي. للتفاصيل بالعربية انظر [القسم العربي](#بالعربية) في نهاية الصفحة.

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-5AA0FF)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)
![Version](https://img.shields.io/badge/version-1.2.0-4ADE80)
![License](https://img.shields.io/badge/license-free-4ADE80)

## Features

- PC name, active network card, local IP, **public (WAN) IP** and gateway in use.
- Live download/upload graphs with matching colour-coded counters.
- One-click gateway switching (Automatic/DHCP or configured static gateways).
- Change the PC's static IPv4 address from the widget.
- Gateway manager (names + IPs) and **Run at Windows startup** in Settings.
- Four languages: English, العربية (RTL), Français, Deutsch.
- **Built-in updater** that follows this repository's GitHub Releases.
- **About window** with the installed version, author, repository link and a
  **Check for updates** button.
- Production installer for `C:\Program Files\NetworkSwitcherWidget`.

## Requirements

- Windows 10/11 (x64)
- Administrator rights (the widget changes routes and IP addresses)

## Installation

Download the latest `NetworkSwitcherWidget-Setup-X.Y.Z.exe` from the
[Releases](https://github.com/mkerieba/NetworkSwitcherWidget/releases/latest) page and run it.

## Build from source

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer.iss
```

The installer is written to `installer\NetworkSwitcherWidget-Setup-<version>.exe`.

## Automatic updates

On launch (and every 6 hours) the widget queries the latest GitHub release:

```
GET https://api.github.com/repos/mkerieba/NetworkSwitcherWidget/releases/latest
```

If the release tag (`vMAJOR.MINOR.PATCH`) is newer than the running build, a banner
appears with an **Update** button. Clicking it downloads the release's installer to
`%TEMP%`, starts it silently, then closes the running widget so the installer can
replace it. When the installation finishes, the installer relaunches the upgraded
widget with administrator rights (no extra UAC prompt) — the app comes back on the
new version by itself.

The same check is available from the **About** window (ⓘ in the title bar), which
also shows the running version, the author and the repository link.

> The repository and its release assets must stay **public** for update checks to
> work without embedding credentials in the app.

## Version history

See [CHANGELOG.md](CHANGELOG.md).

## Versioning standard

This project follows [Semantic Versioning](https://semver.org/):

| Change | Bump | Example |
| --- | --- | --- |
| Bug fix / small tweak | PATCH | `1.1.0` → `1.1.1` |
| New feature (backwards compatible) | MINOR | `1.1.1` → `1.2.0` |
| Breaking change | MAJOR | `1.2.0` → `2.0.0` |

Every release uses the tag `vX.Y.Z` and the asset
`NetworkSwitcherWidget-Setup-X.Y.Z.exe`. See [RELEASING.md](RELEASING.md) for the
complete checklist and the `release.ps1` helper.

## بالعربية

**Network Switcher Widget** أداة عائمة صغيرة تبقى فوق جميع النوافذ وتُظهر حالة الشبكة
في الوقت الحقيقي، وتسمح بتبديل البوابة (Gateway) بسرعة دون فتح إعدادات ويندوز.

### المزايا

- اسم الجهاز، كرت الشبكة المتصل، عنوان IP المحلي، **عنوان IP العام (WAN)** والبوابة المستخدمة.
- رسوم بيانية حيّة لسرعة التنزيل والرفع، مع أرقام ملوّنة مطابقة للرسم.
- تبديل البوابة بنقرة واحدة: تلقائي (DHCP) أو أي بوابة ثابتة تُضيفها.
- تغيير عنوان IPv4 الثابت للجهاز من داخل الأداة.
- إدارة خطوط البوابة، وخيار **التشغيل مع بدء ويندوز** من الإعدادات.
- أربع لغات: الإنجليزية، العربية (من اليمين إلى اليسار)، الفرنسية، الألمانية.
- **نافذة «حول»** تعرض الإصدار الحالي واسم المطوّر ورابط المستودع وزر **التحقق من التحديثات**.
- **تحديث تلقائي:** تفحص الأداة GitHub Releases عند التشغيل وكل 6 ساعات، وتُظهر شريط
  تحديث عند توفّر إصدار أحدث. عند الضغط على «تحديث» تُنزّل المثبّت وتشغّله بصمت،
  ثم تُغلق نفسها ويعيد المثبّت تشغيلها على الإصدار الجديد تلقائياً.

### التثبيت

1. نزّل أحدث ملف `NetworkSwitcherWidget-Setup-X.Y.Z.exe` من صفحة
   [الإصدارات](https://github.com/mkerieba/NetworkSwitcherWidget/releases/latest).
2. شغّل الملف واتبع خطوات المثبّت (يثبّت في `C:\Program Files\NetworkSwitcherWidget`).
3. تحتاج الأداة إلى صلاحيات المسؤول لأنها تعدّل مسارات الشبكة وعناوين IP.

### الإصدارات

يستخدم المشروع **Semantic Versioning** (`MAJOR.MINOR.PATCH`)، وكل إصدار يحمل الوسم
`vX.Y.Z` مع ملف `NetworkSwitcherWidget-Setup-X.Y.Z.exe`. راجع
[RELEASING.md](RELEASING.md) و[CHANGELOG.md](CHANGELOG.md) للتفاصيل.

### المطوّر

تصميم وإعداد **المهندس محمد خيري** — [mkerieba](https://github.com/mkerieba).

## Credits

Designed & Developed By Eng. Mohamed Khairy
