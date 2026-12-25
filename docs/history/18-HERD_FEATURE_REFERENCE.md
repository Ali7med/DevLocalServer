> **Not current · غير محدَّث.** بحثٌ من أغسطس 2026، محفوظ كما كان. ما يُبنى تالياً في [`22`](../../22-COMPETITIVE_ROADMAP.md).

# 18 - مرجع مميزات Laravel Herd (تحليل تنافسي)

الإصدار: 1.0 — الحالة: مرجعي (بحث تنافسي)
تاريخ التوثيق: 2026-08-01
المصدر الرسمي: <https://herd.laravel.com/docs/windows/getting-started/installation>
فهرس التوثيق الكامل (LLM): <https://herd.laravel.com/docs/llms.txt>

---

## الغرض من هذا الملف

توثيق **كل** مميزات Laravel Herd (خصوصاً نسخة Windows) بشكل مفصّل مع روابط
لكل ميزة، لاستخدامها كمرجع تنافسي أثناء بناء **DevServer**.

لكل مجموعة مميزات:
- **الوصف**: ما تفعله الميزة في Herd.
- **الرابط**: صفحة التوثيق الرسمية.
- **فرصة التفوّق**: أين يمكن لـ DevServer أن يكون أفضل.

> ملاحظة نطاق: Herd متخصّص في **PHP/Laravel**. رؤية DevServer
> ([01-PRODUCT_VISION.md](../../01-PRODUCT_VISION.md)) أوسع (إدارة بيئات تطوير عامة).
> نستعير أفضل أفكار Herd في تجربة المستخدم، دون قصر أنفسنا على منظومة PHP.

---

## نظرة عامة على Herd

Herd أداة سطح مكتب لبيئة تطوير PHP محلية، مبنية على أساس **Laravel Valet**.
- **مجاني**: PHP + nginx + Node.js + إدارة مواقع `.test` + أدوات سطر أوامر.
- **Herd Pro** (مدفوع): خدمات (قواعد بيانات/كاش/بحث/تخزين)، بريد محلي،
  أدوات تصحيح متقدمة، وواجهات رسومية للخدمات.
- المنصات: macOS و Windows (بعض المميزات مثل SPX Profiler حصرية لـ macOS).

---

## جدول المحتوى (بالروابط)

| # | المجموعة | الرابط الرسمي |
|---|----------|----------------|
| 1 | التثبيت والبدء | [installation](https://herd.laravel.com/docs/windows/getting-started/installation) |
| 2 | إدارة المواقع (Sites) | [sites](https://herd.laravel.com/docs/windows/getting-started/sites.md) |
| 3 | إدارة إصدارات PHP | [php-versions](https://herd.laravel.com/docs/windows/technology/php-versions.md) |
| 4 | إدارة إصدارات Node.js | [node-versions](https://herd.laravel.com/docs/windows/technology/node-versions.md) |
| 5 | تأمين المواقع (HTTPS/TLS) | [securing-sites](https://herd.laravel.com/docs/windows/sites/securing-sites.md) |
| 6 | مشاركة المواقع (Tunnels) | [sharing-sites](https://herd.laravel.com/docs/windows/sites/sharing-sites.md) |
| 7 | ملف إعداد المشروع `herd.yml` | [herd-yaml](https://herd.laravel.com/docs/windows/sites/herd-yaml.md) |
| 8 | الأطر المدعومة (Drivers) | [supported-frameworks](https://herd.laravel.com/docs/windows/extending-herd/supported-frameworks.md) |
| 9 | خدمات Herd Pro | [services](https://herd.laravel.com/docs/windows/herd-pro-services/services.md) |
| 10 | قواعد البيانات | [databases](https://herd.laravel.com/docs/windows/getting-started/databases.md) |
| 11 | البريد المحلي (Mail) | [mail](https://herd.laravel.com/docs/windows/herd-pro-services/mail.md) |
| 12 | التصحيح: Dumps | [dumps](https://herd.laravel.com/docs/windows/debugging/dumps.md) |
| 13 | التصحيح: Log Viewer | [logs](https://herd.laravel.com/docs/windows/debugging/logs.md) |
| 14 | التصحيح: Xdebug | [xdebug](https://herd.laravel.com/docs/windows/debugging/xdebug.md) |
| 15 | التصحيح: Profiler (SPX) | [profiler](https://herd.laravel.com/docs/windows/debugging/profiler.md) |
| 16 | Tinker / REPL | [tinker](https://herd.laravel.com/docs/windows/debugging/tinker.md) |
| 17 | تكاملات الذكاء الاصطناعي (MCP) | [ai-integrations](https://herd.laravel.com/docs/windows/advanced-usage/ai-integrations.md) |
| 18 | مرجع سطر الأوامر (CLI) | [herd-cli](https://herd.laravel.com/docs/macos/advanced-usage/herd-cli.md) |
| 19 | تكامل Laravel Forge | [laravel-forge](https://herd.laravel.com/docs/macos/integrations/laravel-forge.md) |
| 20 | أدلة الهجرة (MAMP/Sail) | [mamp](https://herd.laravel.com/docs/macos/migration-guides/mamp.md) · [sail](https://herd.laravel.com/docs/macos/migration-guides/sail.md) |

---

## 1) التثبيت والبدء

**الرابط**: <https://herd.laravel.com/docs/windows/getting-started/installation>

- **متطلبات النظام**: Windows 10 أو أحدث + صلاحيات مدير أثناء التثبيت.
- مُثبِّت واحد يحزم: **PHP + nginx + Node.js** وأدوات (`herd`, `php`,
  `laravel`, `composer`, `node`) متاحة مباشرة في الطرفية.
- يُثبّت خدمة **HerdHelper** (تعمل بصلاحيات مرتفعة) لربط المجلدات ونطاقات
  `.test` تلقائياً.
- إرشاد لاستثناء مجلد الإعداد `%USERPROFILE%\.config\herd` من Windows Defender
  لتحسين الأداء.
- روابط: [تحميل ويندوز](https://herd.laravel.com/download/windows) ·
  [شراء Pro](https://herd.laravel.com/checkout).

**فرصة التفوّق (DevServer):**
- مُثبِّت لا يتطلب رفع صلاحيات دائم؛ عزل عملية الرفع في مكوّن
  `DevServer.Elevation` عند الحاجة فقط (راجع [02-SYSTEM_ARCHITECTURE.md](../../02-SYSTEM_ARCHITECTURE.md)).
- استثناءات مكافح الفيروسات تلقائياً (بموافقة المستخدم) بدل خطوات يدوية.
- تثبيت **مكوّنات عند الطلب** بدل حزمة واحدة كبيرة (راجع
  [03-PACKAGE_SYSTEM.md](../../03-PACKAGE_SYSTEM.md)).

---

## 2) إدارة المواقع (Sites)

**الرابط**: <https://herd.laravel.com/docs/windows/getting-started/sites.md>

- **Parked Paths**: أي مجلد داخل مسار «مركون» يُخدَم تلقائياً على
  `http://<اسم-المجلد>.test`. الافتراضي `%USERPROFILE%\Herd`.
- **Linked Sites**: ربط مشروع من أي مكان بـ `herd link` مع نطاق مخصّص اختياري.
- **Site Manager (GUI)**: معالج رسومي لإنشاء تطبيقات Laravel جديدة وإدارتها.
- تكامل مع محررات (PhpStorm / VS Code / Sublime) عبر أزرار أو `herd edit`.
- عرض معلومات التطبيق (`php artisan about` لتطبيقات Laravel).
- دعم SQLite بدون بيانات اعتماد + تكامل Tinkerwell و TablePlus عند اكتشافهما.

**فرصة التفوّق:**
- نظام مشاريع صريح ومنظّم ([04-PROJECT_SYSTEM.md](../../04-PROJECT_SYSTEM.md)) بدل
  الاعتماد فقط على «ركن المجلدات».
- ملفات تعريف تطوير (Profiles) لتجميع الأدوات/الخدمات لكل مشروع.

---

## 3) إدارة إصدارات PHP

**الرابط**: <https://herd.laravel.com/docs/windows/technology/php-versions.md>

- إصدار عام افتراضي (PHP 8.5) قابل للتبديل عبر GUI أو `herd use 8.2`.
- تثبيت/تحديث: `herd php:install 8.3` · `herd php:update 8.4` · `herd php:list`.
- **العزل لكل موقع (Isolation)**: `herd isolate 8.0` من مجلد الموقع، مع
  `herd isolated` / `herd unisolate` للإدارة.
- أوامر وكيلة: `herd php` · `herd composer` · `herd which-php`.
- إعدادات: `herd ini` لفتح `php.ini`، مع صفحات
  [php-settings](https://herd.laravel.com/docs/macos/technology/php-settings.md) و
  [php-extensions](https://herd.laravel.com/docs/macos/technology/php-extensions.md).

**فرصة التفوّق:**
- نظام إصدارات عام لأي أداة (وليس PHP فقط) — راجع
  [10-TECHNOLOGY_STACK.md](../../10-TECHNOLOGY_STACK.md) و [03-PACKAGE_SYSTEM.md](../../03-PACKAGE_SYSTEM.md).
- تبديل آمن مع تحقق من الاعتماديات وتراجع (rollback).

---

## 4) إدارة إصدارات Node.js

**الرابط**: <https://herd.laravel.com/docs/windows/technology/node-versions.md>

- تكامل مدمج مع **nvm**: `nvm install 20` · `nvm use 20` · `nvm list` · `nvm uninstall`.
- عزل نسخة Node لكل مجلد (`nvm use` بدون وسيط يقرأ إعداد المجلد).
- أوامر Herd: `herd isolate-node` · `herd unisolate-node` · `herd isolated-node`.
- تثبيت أحدث نسخة تلقائياً عند الإعداد.

**فرصة التفوّق:**
- إدارة إصدارات موحّدة عبر نفس واجهة الحِزم بدل الاعتماد على nvm خارجي.

---

## 5) تأمين المواقع (HTTPS / TLS)

**الرابط**: <https://herd.laravel.com/docs/windows/sites/securing-sites.md>

- خدمة المواقع عبر TLS مع **HTTP/2** (مفيد لاختبار عمليات التحويل والكوكيز الآمنة).
- GUI: تبويب Sites فيه مفتاح لكل موقع (قفل مغلق = مؤمّن).
- CLI: `herd secure [site]` · `herd unsecure [site]` · `herd secured` (يعرض تواريخ
  انتهاء الشهادات).
- إنشاء شهادة TLS محلية موثوقة للنطاق تلقائياً.

**فرصة التفوّق:**
- إدارة مرجع شهادات محلي (CA) شفّاف مع تجديد تلقائي وعرض حالة الشهادات.
- دعم استيراد شهادات مخصّصة (فجوة في Herd).

---

## 6) مشاركة المواقع (Public Tunnels)

**الرابط**: <https://herd.laravel.com/docs/windows/sites/sharing-sites.md>

- كشف موقع محلي للإنترنت عبر نفق: `herd share https://your-site.test`.
- المزوّد الافتراضي **Expose** (يتطلب حساب مجاني + رمز مصادقة)، وبديل **ngrok**.
- قدرات: نطاق فرعي مخصّص، اختيار منطقة الخادم، حماية Basic Auth، دعم HTTPS،
  اختبار Webhooks، اختبار متعدد الأجهزة، مشاركة مؤقتة مع العملاء.
- `herd fetch-share-url` لجلب رابط النفق الحالي.

**فرصة التفوّق:**
- تجريدة مزوّد أنفاق قابلة للتوسعة (Expose/ngrok/Cloudflare) عبر واجهة موحّدة.

---

## 7) ملف إعداد المشروع `herd.yml`

**الرابط**: <https://herd.laravel.com/docs/windows/sites/herd-yaml.md>

- ملف يُشارَك داخل المستودع لتوحيد بيئة الفريق. يُنشأ عبر `herd init` (معالج).
- يضبط: اسم المشروع، الأسماء البديلة (aliases/نطاقات متعددة)، إصدار PHP المعزول،
  شهادات TLS، الخدمات وإصداراتها (Pro)، وتعيين المنافذ (`${DB_PORT}` أو ثابت).
- `herd init:fresh` لإنشاء ملف جديد نظيف.

**فرصة التفوّق:**
- ملف إعداد للمشروع + **قفل إصدارات** (lockfile) لضمان تطابق دقيق بين الأجهزة
  (راجع [05-CONFIGURATION_SYSTEM.md](../../05-CONFIGURATION_SYSTEM.md) و
  [17-PACKAGE_DECLARATION.md](../../17-PACKAGE_DECLARATION.md)).

---

## 8) الأطر المدعومة (Drivers)

**الرابط**: <https://herd.laravel.com/docs/windows/extending-herd/supported-frameworks.md>

- **أطر**: Laravel, CakePHP 3, Slim, Symfony, Zend.
- **أنظمة إدارة محتوى**: Bedrock, Contao, Craft, Drupal, ExpressionEngine,
  Jigsaw, Joomla!, Kirby, OctoberCMS, Sculpin, Statamic, WordPress.
- **تجارة إلكترونية**: Magento 2.
- **Custom Drivers**: كتابة درايفر مخصّص لخدمة أطر غير مدعومة
  ([custom-drivers](https://herd.laravel.com/docs/macos/extending-herd/custom-drivers.md)).

**فرصة التفوّق:**
- نظام قوالب/درايفرات موسّع لا يقتصر على PHP (Node, Python, ...).

---

## 9) خدمات Herd Pro

**الرابط**: <https://herd.laravel.com/docs/windows/herd-pro-services/services.md>

الخدمات المدعومة (كل خدمة لها صفحة مستقلة):

| الخدمة | الرابط |
|--------|--------|
| MySQL | [mysql](https://herd.laravel.com/docs/macos/herd-pro-services/mysql.md) |
| MariaDB | [mariadb](https://herd.laravel.com/docs/macos/herd-pro-services/mariadb.md) |
| PostgreSQL | [postgresql](https://herd.laravel.com/docs/macos/herd-pro-services/postgresql.md) |
| MongoDB | [mongodb](https://herd.laravel.com/docs/macos/herd-pro-services/mongodb.md) |
| Redis | [redis](https://herd.laravel.com/docs/macos/herd-pro-services/redis.md) |
| Valkey | [valkey](https://herd.laravel.com/docs/macos/herd-pro-services/valkey.md) |
| Meilisearch | [meilisearch](https://herd.laravel.com/docs/macos/herd-pro-services/meilisearch.md) |
| Typesense | [typesense](https://herd.laravel.com/docs/macos/herd-pro-services/typesense.md) |
| MinIO | [minio](https://herd.laravel.com/docs/macos/herd-pro-services/minio.md) |
| RustFS | [rustfs](https://herd.laravel.com/docs/macos/herd-pro-services/rustfs.md) |
| Laravel Reverb | [laravel-reverb](https://herd.laravel.com/docs/macos/herd-pro-services/laravel-reverb.md) |
| مصفوفة الإصدارات | [service-versions](https://herd.laravel.com/docs/macos/herd-pro-services/service-versions.md) |

**الإدارة:**
- **GUI**: إضافة/إدارة نُسخ من لوحة الإعدادات، لكل خدمة مجلد ثنائيات ومجلد بيانات منفصل.
- **CLI**: `herd services:list` · `services:available` · `services:versions` ·
  `services:create` · `services:start` · `services:stop` · `services:clone` ·
  `services:delete`. الأوامر تفاعلية (تقترح خيارات عند عدم تحديد هدف).
- عزل نُسخ متعددة من نفس الخدمة بإصدارات وبورتات مختلفة + استنساخ (clone) بالبيانات.

**فرصة التفوّق:**
- إدارة خدمات موحّدة ([02-SYSTEM_ARCHITECTURE.md](../../02-SYSTEM_ARCHITECTURE.md)) مع
  كشف تعارض المنافذ وحلّه تلقائياً — أحد أبرز آلام المطوّرين في الرؤية.
- جعل الخدمات **مجانية** (Herd يقفلها خلف Pro) كميزة تنافسية مباشرة.

---

## 10) قواعد البيانات

**الرابط**: <https://herd.laravel.com/docs/windows/getting-started/databases.md>

- إضافات PHP مدمجة: MySQL, PostgreSQL, MongoDB, Redis, SQLite.
- **SQLite** افتراضي لتطبيقات Laravel الجديدة (بدون خدمة خارجية).
- Herd Pro: واجهة رسومية لتشغيل قواعد البيانات «في ثوانٍ».
- تكامل مع أدوات خارجية (TablePlus/DBngin).

**فرصة التفوّق:**
- عميل قاعدة بيانات مدمج بسيط + إدارة بيانات الاعتماد بأمان
  (راجع تحذيرات الأمان في [11-NON_FUNCTIONAL_REQUIREMENTS.md](../../11-NON_FUNCTIONAL_REQUIREMENTS.md)).

---

## 11) البريد المحلي (Mail)

**الرابط**: <https://herd.laravel.com/docs/windows/herd-pro-services/mail.md>

- خادم SMTP محلي يلتقط **كل** البريد الصادر ويمنع إرساله فعلياً.
- منفذ افتراضي **2525** (قابل للتغيير)، إعداد تلقائي لمواقع Laravel الجديدة.
- واجهة بريد مدمجة: صناديق منفصلة لكل مشروع، عرض الترويسات، مصدر HTML/الخام،
  إدارة المرفقات (مجلد لكل رسالة)، حذف رسائل/صناديق، تصفير كامل من الإعدادات.

**فرصة التفوّق:**
- التقاط بريد مجاني ومدمج (بدل Pro) + دعم عرض في المتصفح.

---

## 12) التصحيح — Dumps

**الرابط**: <https://herd.laravel.com/docs/windows/debugging/dumps.md>

- اعتراض `dump()` و `dd()` وعرضها في نافذة مخصّصة (لا تكسر تخطيط الصفحة/SPA).
- يلتقط أيضاً: استعلامات Eloquent (مع تصفية بالمدة)، الوظائف (Jobs) المُرسلة،
  الـ Views المعروضة وبياناتها، طلبات HTTP الصادرة، وتجميع السجلات لكل طلب.
- تفعيل عبر أيقونة الهوائي في شريط العنوان أو اختصار لوحة مفاتيح.
- يعتمد على **إضافة PHP خاصة بـ Herd** يجب تفعيلها في `php.ini`.

**فرصة التفوّق:**
- لوحة تصحيح موحّدة (Dumps + Logs + HTTP) قابلة للتوسعة لأطر متعددة.

---

## 13) التصحيح — Log Viewer

**الرابط**: <https://herd.laravel.com/docs/windows/debugging/logs.md>

- عارض سجلات مدمج (يتطلب PHP 8.0+). يستطلع السجلات الجديدة كل بضع ثوانٍ.
- تبديل بين المشاريع وملفات السجل (rotation)، بحث شامل + بحث داخل الإدخال الواحد.
- مسارات سجلات مخصّصة عبر الدرايفرات، وربط مع ميزة Dumps.

**فرصة التفوّق:**
- عارض سجلات عام لأي أداة/خدمة، مع بث حي (tail) وتصفية متقدمة —
  يتقاطع مع [07-DIAGNOSTICS_AND_REPAIR.md](../../07-DIAGNOSTICS_AND_REPAIR.md).

---

## 14) التصحيح — Xdebug

**الرابط**: <https://herd.laravel.com/docs/windows/debugging/xdebug.md>

- إضافات PHP مضمّنة للتصحيح الخطوي (Step Debugging)، تفعيل يدوي عبر `php.ini`.
- `xdebug.start_upon_error=yes` للتصحيح عند الأخطاء.
- **Pro**: تفعيل تلقائي عبر ترويسة/إضافة متصفح Xdebug، واكتشاف تلقائي
  ([xdebug-detection](https://herd.laravel.com/docs/macos/debugging/xdebug-detection.md)).
- أوامر: `herd debug` (يشغّل PHP مع debug.ini) · `herd coverage` (تغطية الاختبارات).

**فرصة التفوّق:**
- تفعيل/تعطيل Xdebug بنقرة واحدة من الواجهة دون تعديل يدوي لـ `php.ini`.

---

## 15) التصحيح — Profiler (SPX)

**الرابط**: <https://herd.laravel.com/docs/windows/debugging/profiler.md>

- تحليل أداء عبر إضافة **SPX**.
- ⚠️ **غير متاح على Windows** — حصري لـ macOS.

**فرصة التفوّق:**
- **فجوة واضحة**: توفير مُحلّل أداء يعمل على Windows يمنحنا ميزة مباشرة.

---

## 16) Tinker / REPL

**الرابط**: <https://herd.laravel.com/docs/windows/debugging/tinker.md>

- REPL من Laravel للتفاعل مع التطبيق: `herd tinker` أو زر في إعدادات الموقع أو اختصار.
- تكامل **Tinkerwell**: فتح تبويب بالمشروع النشط، تحرير متعدد الأسطر، إكمال تلقائي،
  وصول SSH، توافق تلقائي مع نسخة PHP.

**فرصة التفوّق:**
- REPL/طرفية مدمجة واعية بسياق المشروع (نسخة الأداة، متغيّرات البيئة).

---

## 17) تكاملات الذكاء الاصطناعي (MCP)

**الرابط**: <https://herd.laravel.com/docs/windows/advanced-usage/ai-integrations.md>

- Herd يوفّر **خادم MCP** لتمكين وكلاء الذكاء من إدارة البيئة أثناء التطوير.
- **Prompts**: `debug_site` (استعلامات/وظائف/سجلات/dumps/طلبات HTTP).
- **Resources**: `site_information` (روابط محلية، متغيّرات بيئة، نسخ PHP/Node).
- **Tools**: اكتشاف/تثبيت/تشغيل الخدمات وجلب متغيّرات الاتصال، إدارة نسخ PHP،
  إدارة المواقع (HTTPS/عزل)، معلومات آخر نشر عبر Forge.
- تكامل تلقائي مع Claude Code و Cursor و Junie و Windsurf.

**فرصة التفوّق:**
- الذكاء الاصطناعي خارج نطاق [01-PRODUCT_VISION.md](../../01-PRODUCT_VISION.md) للإصدار 1،
  لكنه مرشّح قوي لخارطة الطريق ([09-IMPLEMENTATION_ROADMAP.md](../../09-IMPLEMENTATION_ROADMAP.md)).

---

## 18) مرجع سطر الأوامر (CLI) الكامل

**الرابط**: <https://herd.laravel.com/docs/macos/advanced-usage/herd-cli.md>

### إدارة المواقع
`herd park` · `herd parked` · `herd forget` · `herd link` · `herd links` ·
`herd unlink` · `herd sites` · `herd paths` · `herd open` · `herd db` ·
`herd edit` · `herd site-information` · `herd which`

### إصدارات PHP
`herd use` · `herd isolate` · `herd unisolate` · `herd isolated` · `herd php` ·
`herd composer` · `herd which-php` · `herd ini` · `herd php:list` ·
`herd php:install` · `herd php:update`

### إصدارات Node.js
`herd isolate-node` · `herd unisolate-node` · `herd isolated-node`

### SSL/TLS
`herd secure` · `herd unsecure` · `herd secured`

### الوكلاء (Proxies)
`herd proxy` · `herd unproxy` · `herd proxies`

### الخدمات (Pro)
`herd services:list` · `services:available` · `services:versions` ·
`services:create` · `services:start` · `services:stop` · `services:clone` ·
`services:delete`

### التصحيح
`herd debug` · `herd coverage` · `herd debug:start` (Pro) · `herd debug:stop` (Pro) ·
`herd log` · `herd logs` (Pro) · `herd tinker`

### المشاركة
`herd share` · `herd fetch-share-url`

### الإعداد
`herd loopback` · `herd directory-listing`

### الخدمات الأساسية
`herd start` · `herd stop` · `herd restart`

### التهيئة والأدوات
`herd init` · `herd init:fresh` · `herd laravel:update`

**فرصة التفوّق:**
- CLI + GUI متكافئان في القدرات، مع مخرجات قابلة للبرمجة (JSON) للأتمتة.

---

## 19) تكاملات وأدلة إضافية

- **Laravel Forge**: نشر وتنفيذ مهام شائعة من داخل Herd —
  <https://herd.laravel.com/docs/macos/integrations/laravel-forge.md>
- **الهجرة من MAMP**: <https://herd.laravel.com/docs/macos/migration-guides/mamp.md>
- **الهجرة من Sail**: <https://herd.laravel.com/docs/macos/migration-guides/sail.md>
- **إعداد Nginx**: <https://herd.laravel.com/docs/macos/sites/nginx-configuration.md>
- **المصادقة الاجتماعية**: <https://herd.laravel.com/docs/macos/advanced-usage/social-auth.md>
- **الاختصارات**: <https://herd.laravel.com/docs/macos/advanced-usage/shortcuts.md>
- **استكشاف الأخطاء**: <https://herd.laravel.com/docs/macos/troubleshooting/common-issues.md>
- **سجل التغييرات**: <https://herd.laravel.com/docs/macos/changelog/index.md>
- **مرجع OpenAPI**: <https://herd.laravel.com/docs/api-reference/openapi.json>

---

## مقارنة: Herd Free مقابل Herd Pro

| القدرة | Free | Pro |
|--------|:----:|:---:|
| PHP + nginx + Node.js | ✅ | ✅ |
| مواقع `.test` + Parking/Linking | ✅ | ✅ |
| HTTPS/TLS محلي | ✅ | ✅ |
| مشاركة عبر أنفاق | ✅ | ✅ |
| عزل إصدارات PHP/Node | ✅ | ✅ |
| Xdebug (يدوي) | ✅ | ✅ |
| خدمات (MySQL/PostgreSQL/Redis/...) GUI | ❌ | ✅ |
| البريد المحلي (Mail) | ❌ | ✅ |
| Dumps / Log Viewer / Debug UI | ❌ | ✅ |
| اكتشاف Xdebug التلقائي | ❌ | ✅ |

---

## خلاصة: أين نتفوّق على Herd (فرص DevServer)

1. **الخدمات مجاناً**: أهم مميزات Herd (قواعد بيانات/بريد/تصحيح) خلف جدار مدفوع —
   تقديمها مجاناً ميزة تنافسية مباشرة.
2. **مُحلّل أداء على Windows**: SPX غير متاح على ويندوز — فجوة نملؤها.
3. **إدارة منافذ ذكية**: كشف وحلّ تعارض المنافذ تلقائياً (ألم رئيسي في الرؤية).
4. **تشخيص وإصلاح**: نظام Diagnostics & Repair مخصّص
   ([07-DIAGNOSTICS_AND_REPAIR.md](../../07-DIAGNOSTICS_AND_REPAIR.md)) — Herd يكتفي بصفحة
   استكشاف أخطاء.
5. **ما وراء PHP**: بنية حِزم/إصدارات عامة لا تقتصر على منظومة Laravel.
6. **إعلان قابل للنقل + قفل إصدارات**: إعادة إنشاء البيئة بدقة على جهاز جديد
   ([17-PACKAGE_DECLARATION.md](../../17-PACKAGE_DECLARATION.md)).
7. **رفع صلاحيات عند الطلب فقط**: بدل خدمة helper دائمة مرتفعة الصلاحيات.
8. **CLI برمجي (JSON)**: مخرجات منظّمة للأتمتة إلى جانب الواجهة الرسومية.

> **ما يجب تبنّيه من Herd** (تجربة مستخدم ممتازة): سهولة `.test` التلقائية،
> عزل الإصدارات لكل مشروع، ملف `herd.yml` لتوحيد الفريق، وواجهة الخدمات «في ثوانٍ».

---

## المراجع

- الصفحة الأساسية للطلب: <https://herd.laravel.com/docs/windows/getting-started/installation>
- فهرس التوثيق (LLM): <https://herd.laravel.com/docs/llms.txt>
- تحميل ويندوز: <https://herd.laravel.com/download/windows>
- الموقع الرسمي: <https://herd.laravel.com>

*تم توثيق هذا الملف من التوثيق الرسمي لـ Herd بتاريخ 2026-08-01. قد تتغيّر
المميزات مع الإصدارات — راجع سجل التغييرات الرسمي عند الحاجة.*
