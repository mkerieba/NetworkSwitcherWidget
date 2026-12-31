# Network Switcher Widget

A floating, always-on-top Windows widget that shows live network information and lets you switch between gateways in one click.

> **بالعربية:** أداة عائمة دائمة الظهور على سطح المكتب تعرض معلومات الشبكة الحيّة وتتيح تبديل البوابة بنقرة واحدة، مع رسوم بيانية للسرعة، وعنوان IP العام، وتحديث تلقائي. للتفاصيل بالعربية انظر [القسم العربي](#بالعربية) في نهاية الصفحة.

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-5AA0FF)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)
![Version](https://img.shields.io/badge/version-1.7.0-4ADE80)
![License](https://img.shields.io/badge/license-free-4ADE80)

## Features

- PC name, active network card, local IP, **public (WAN) IP with the ISP logo and name**, and gateway in use.
- **Opens on the network card that actually carries the internet connection** (best-route interface).
- **Connection quality test** (grade + bottleneck diagnosis: download, upload, bufferbloat/congestion or latency).
- **Slide-out side panel** with the total network activity graph and the **top 5 applications by download and by upload** over a rolling **10-second window** — shown with the real Windows application name and its app/company **logo** (Windows built-in components use the Microsoft logo; the executable file is in the tooltip) — each with live curves. Hover near the handle on the widget's edge to open it.
- **Activity history**: the **History** button in the side panel opens a history view with the **same sections as the side panel** — total activity, top 5 apps download and top 5 apps upload with icons and average speeds — for a range picked from a popup menu (**last 30 minutes / last hour / last 24 hours / last week**). Total and per-application history is saved across restarts and updates live.
- **Network devices panel**: hover the handle on the opposite edge of the widget for an automatic scan of the devices on the local network — **name, type** (Computer / Laptop, Mobile, Router, Switch, Wireless AP), **IP address and connection medium** — with a **green light** for devices that came back after a disconnection (recognised by MAC address even if renamed).
- One-click gateway switching (Automatic/DHCP or configured static gateways).
- Change the PC's static IPv4 address from the widget.
- Gateway manager (names + IPs) and **Run at Windows startup** in Settings.
- Four languages: English, العربية (RTL), Français, Deutsch.
- **Built-in updater** that follows this repository's GitHub Releases, with a **What's New** window after each update.
- **About window** with the installed version, author, repository link, **Check for updates** and **What's new** buttons.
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

On the first launch after an update, a **What's New** window lists the changes in
the new version. It can be reopened from **About → What's new**.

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

- اسم الجهاز، كرت الشبكة المتصل، عنوان IP المحلي، **عنوان IP العام مع لوجو واسم مزوّد خدمة الإنترنت**، والبوابة المستخدمة.
- تفتح الأداة تلقائياً على **كارت الشبكة الذي يوجد من خلاله اتصال فعلي بالإنترنت**.
- **اختبار جودة الاتصال**: يعرض مستوى الجودة (ممتاز/جيد/متوسط/ضعيف) ويحدد منطقة الاختناق (سرعة التنزيل، سرعة الرفع، ازدحام الشبكة، أو زمن الاستجابة).
- **نافذة جانبية منزلقة** تعرض منحنيات نشاط الشبكة الكلي و**أعلى 5 تطبيقات استهلاكاً لسرعة التنزيل وأعلى 5 لسرعة الرفع** بمتوسط على مدى **10 ثوانٍ**، مع **اسم التطبيق الفعلي المثبّت على ويندوز** ولوجو التطبيق/الشركة الخاص به (مكوّنات ويندوز المدمجة تظهر بلوجو مايكروسوفت، والملف التنفيذي يظهر في التلميح) ومنحنيات حيّة لكل تطبيق. تُفتح بمجرد اقتراب مؤشر الماوس من المقبض على حافة الأداة.
- **سجل النشاط**: زر **السجل** في اللوحة الجانبية يفتح عرض السجل **بنفس أقسام اللوحة الجانبية** — نشاط الشبكة الكلي، وأعلى 5 تطبيقات تنزيلاً، وأعلى 5 تطبيقات رفعاً مع الأيقونات والأسماء ومتوسط السرعات — لفترة تختارها من قائمة منبثقة (**آخر 30 دقيقة / آخر ساعة / آخر 24 ساعة / آخر أسبوع**). يُحفظ السجل الكلي وسجل كل تطبيق ويُستعاد بعد إعادة التشغيل ويتحدّث مباشرةً أثناء العرض.
- **نافذة أجهزة الشبكة**: قرّب الماوس من المقبض على الحافة المقابلة للأداة لفحص أجهزة الشبكة المحلية تلقائياً — **الاسم، النوع** (كمبيوتر / لابتوب، موبايل، راوتر، سويتش، وحدة لاسلكية)، **عنوان IP ووسيلة الاتصال** — مع **ضوء أخضر** للجهاز الذي عاد إلى الشبكة بعد انقطاع (يُتعرَّف عليه عبر عنوان MAC حتى لو تغيّر اسمه أو عنوان IP).
- تبديل البوابة بنقرة واحدة: تلقائي (DHCP) أو أي بوابة ثابتة تُضيفها.
- تغيير عنوان IPv4 الثابت للجهاز من داخل الأداة.
- إدارة خطوط البوابة، وخيار **التشغيل مع بدء ويندوز** من الإعدادات.
- أربع لغات: الإنجليزية، العربية (من اليمين إلى اليسار)، الفرنسية، الألمانية.
- **نافذة «حول»** تعرض الإصدار الحالي واسم المطوّر ورابط المستودع وزر **التحقق من التحديثات** وزر **ما الجديد**.
- **نافذة «ما الجديد»** تظهر للمستخدم بعد كل تحديث بما أُضيف في الإصدار الجديد.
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
