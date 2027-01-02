# Network Switcher Widget

A floating, always-on-top Windows widget that shows live network information and lets you switch between gateways in one click.

> **بالعربية:** أداة عائمة دائمة الظهور على سطح المكتب تعرض معلومات الشبكة الحيّة وتتيح تبديل البوابة بنقرة واحدة، مع رسوم بيانية للسرعة، وعنوان IP العام، وتحديث تلقائي. للتفاصيل بالعربية انظر [القسم العربي](#بالعربية) في نهاية الصفحة.

![Platform](https://img.shields.io/badge/platform-Windows%2010%2F11-5AA0FF)
![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)
![Version](https://img.shields.io/badge/version-1.13.0-4ADE80)
![License](https://img.shields.io/badge/license-free-4ADE80)

## Features

- PC name, active network card, local IP, **public (WAN) IP with the ISP logo and name**, and gateway in use.
- **Opens on the network card that actually carries the internet connection** (best-route interface).
- **Connection quality test** (grade + bottleneck diagnosis: download, upload, bufferbloat/congestion or latency).
- **Unified slide-out activity panel**: total network activity graph and the **top 5 applications by download and by upload** over a rolling **10-second window** (with the real Windows application name and app/company **logo**; the executable file is in the tooltip), live curves and a range dropdown (**Live / Last 30 minutes / Last hour / Last 24 hours / Last week**) to view the same interface as saved history. Hover near the handle on the widget's edge to open it.
- **Activity history**: total and per-application activity is saved across restarts and updates live, **per network profile** (stored/restored separately for each network).
- **Network profiles**: each network is saved as its own profile, identified by the **gateway's MAC address** (or a **fingerprint** when the MAC cannot be read, built from the gateway's HTTP/TLS/name signals). Connecting to a new gateway creates a new profile and asks for the **network name**; reconnecting to a known gateway recalls only that profile's devices and history.
- **Network devices panel**: hover the handle on the opposite edge of the widget for an automatic scan of the current network — **name** with the **MAC address and type** beneath it (Desktop, Laptop, Mini PC, Tablet, Mobile, TV, Router, Switch, Wireless AP, Network printer), **IP address**. A **green light** means the device is currently online (off while absent) — a device is never listed as both online and offline. The PC running the widget is highlighted as **(You)**, the gateway as **(Your Gateway)**, and devices that also exist in other saved networks show those network names beside them. Each device has a **Switch** button (adds/removes it from the main window's gateway list), an **Edit** button (rename, type, one of **5 colours**, SNMP version/community/port, and **system-tray notifications** when the device comes back online and/or goes offline — with a different alert for each state) and an **SNMP** button (enabled when readings exist) that opens the latest SNMP data and reading history (stored per profile). A **Reset** button deletes the profile of the currently connected network and re-registers its devices from a fresh scan, without touching any other saved network. The devices panel scrollbar is styled to match the dark widget theme, and the main widget fits all its sections without any scrollbar.
- **Gateway line names**: if a gateway line's IP matches a discovered device, the widget shows that device's name instead of the configured line name.
- One-click gateway switching (Automatic/DHCP or gateways added from the devices panel's **Switch** buttons).
- Change the PC's static IPv4 address from the widget.
- Four languages: English, العربية (RTL), Français, Deutsch.
- **Built-in updater** that follows this repository's GitHub Releases: an update notification appears and the installer downloads automatically with a progress line; when finished, a restart confirmation with a **10-second countdown** appears and the widget restarts and installs automatically unless declined. A **What's New** window lists the changes after each update.
- **About window** with the installed version, author, repository link, **Check for updates**, **What's new**, language and **Run at Windows startup** options.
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
appears and the release installer starts downloading automatically to `%TEMP%` with
a completion progress line. When the download finishes, a confirmation window asks
to restart the widget with a **10-second countdown**: if the user does not decline,
the installer starts silently and the running widget closes so it can be replaced.
When the installation finishes, the installer relaunches the upgraded widget with
administrator rights (no extra UAC prompt) — the app comes back on the new version
by itself.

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
- **اللوحة الجانبية الموحّدة للنشاط**: منحنيات نشاط الشبكة الكلي و**أعلى 5 تطبيقات استهلاكاً لسرعة التنزيل وأعلى 5 لسرعة الرفع** بمتوسط على مدى **10 ثوانٍ** (مع اسم التطبيق الفعلي ولوجو التطبيق/الشركة، والملف التنفيذي في التلميح)، مع قائمة منسدلة للفترة (**قراءة حية / آخر 30 دقيقة / آخر ساعة / آخر 24 ساعة / آخر أسبوع**) لعرض نفس الواجهة للسجل المحفوظ. تُفتح بمجرد اقتراب مؤشر الماوس من المقبض على حافة الأداة.
- **سجل النشاط**: يُحفظ نشاط الشبكة الكلي ونشاط كل تطبيق ويُستعاد بعد إعادة التشغيل ويتحدّث مباشرةً، **لكل ملف شبكة (Profile) على حدة** (يُخزَّن ويُستدعى بشكل منفصل لكل شبكة).
- **ملفات تعريف الشبكات (Profiles)**: كل شبكة تُحفظ كملف خاص بها يُعرَّف بعنوان **MAC الخاص بالبوابة (Gateway)** أو بـ **Fingerprint** عند تعذّر قراءة الـ MAC (من إشارات HTTP/TLS/الاسم الخاصة بالبوابة). الاتصال ببوابة جديدة يُنشئ ملفاً جديداً ويطلب **اسم الشبكة**؛ والعودة لبوابة معروفة تستدعي أجهزة وسجل تلك الشبكة فقط.
- **نافذة أجهزة الشبكة**: قرّب الماوس من المقبض على الحافة المقابلة للأداة لفحص أجهزة الشبكة الحالية تلقائياً — **الاسم** وأسفله **عنوان MAC والنوع** (جهاز مكتبي، لابتوب، Mini PC، جهاز لوحي، موبايل، تلفزيون، راوتر، سويتش، وحدة لاسلكية، طابعة شبكية)، **عنوان IP**. **الضوء الأخضر** يعني أن الجهاز متصل حالياً بالشبكة (وينطفئ أثناء غيابه) — ولا يظهر الجهاز متصلاً ومنفصلاً في نفس الوقت. الجهاز الذي تستخدمه مميز بلون مختلف وبجانبه **(You)**، والبوابة مميزة بلون مختلف وبجانبها **(Your Gateway)**، والأجهزة الموجودة في شبكات أخرى محفوظة تظهر بجانبها أسماء تلك الشبكات. بجانب كل جهاز زر **Switch** (إضافة/إزالة الجهاز من قائمة البوابات في النافذة الرئيسية)، وزر **تعديل** (الاسم، النوع، **لون الجهاز من بين 5 ألوان**، إعدادات SNMP، و**تنبيهات في شريط المهام (Tray)** عند عودة الجهاز Online و/أو انقطاعه Offline مع تمييز مختلف لكل حالة)، وزر **SNMP** (يُفعّل عند وجود قراءات) يفتح أحدث بيانات SNMP وسجل القراءات (المحفوظ لكل ملف شبكة). وزر **Reset (إعادة تعيين)** يحذف ملف الشبكة المتصل بها حالياً ويعيد تسجيل أجهزتها من فحص جديد دون المساس بأي شبكة أخرى محفوظة. شريط التمرير في نافذة الأجهزة مصمم ليطابق الثيم الداكن للأداة، وواجهة الـ widget الرئيسية تتسع لكل محتواها بدون أي شريط تمرير.
- **أسماء خطوط البوابة**: إذا طابق IP خط البوابة عنوان IP لجهاز مكتشف، تعرض الأداة اسم الجهاز بدلاً من اسم الخط المُعدّ.
- تبديل البوابة بنقرة واحدة: تلقائي (DHCP) أو البوابات المضافة من أزرار **Switch** في نافذة الأجهزة.
- تغيير عنوان IPv4 الثابت للجهاز من داخل الأداة.
- أربع لغات: الإنجليزية، العربية (من اليمين إلى اليسار)، الفرنسية، الألمانية.
- **نافذة «حول»** تعرض الإصدار الحالي واسم المطوّر ورابط المستودع وزر **التحقق من التحديثات** وزر **ما الجديد**، مع خيارات اللغة و**التشغيل مع بدء ويندوز**.
- **نافذة «ما الجديد»** تظهر للمستخدم بعد كل تحديث بما أُضيف في الإصدار الجديد.
- **تحديث تلقائي:** تفحص الأداة GitHub Releases عند التشغيل وكل 6 ساعات، ويظهر إشعار بوجود تحديث ويبدأ تنزيل المثبّت تلقائياً مع خط اكتمال. بعد انتهاء التنزيل تظهر نافذة تأكيد لإعادة التشغيل مع **عد تنازلي 10 ثوانٍ**؛ إذا لم يرفض المستخدم يُشغَّل المثبّت بصمت وتُغلق الأداة ثم يعيد المثبّت تشغيلها على الإصدار الجديد تلقائياً.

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
