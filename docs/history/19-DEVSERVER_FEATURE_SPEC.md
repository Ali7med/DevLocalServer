> **Not current · غير محدَّث.** مسودة من أغسطس 2026، محفوظة كما كانت. ما يعمل اليوم في [`README`](../../README.md)، وما يُبنى تالياً في [`22`](../../22-COMPETITIVE_ROADMAP.md).

# 19 - مواصفة مميزات DevServer (مقابلة مع Herd)

الإصدار: 1.0 — الحالة: مسودة للمراجعة (مشتقة من التحليل التنافسي)
تاريخ: 2026-08-01
المرجع التنافسي: [18-HERD_FEATURE_REFERENCE.md](18-HERD_FEATURE_REFERENCE.md)

---

## الغرض

تحويل «فرص التفوّق» على Herd إلى **مواصفة مميزات لـ DevServer**، بمقابلة مباشرة:

> ميزة Herd  ←  نظيرتها في DevServer  ←  الوحدة المسؤولة  ←  حالتها في الإصدار 1

هذا الملف **مشتقّ** من الوثائق المقفلة ولا يعدّلها. أي تعارض يُحسم لصالح:
[01-PRODUCT_VISION.md](../../01-PRODUCT_VISION.md) ·
[02-SYSTEM_ARCHITECTURE.md](../../02-SYSTEM_ARCHITECTURE.md) ·
[09-IMPLEMENTATION_ROADMAP.md](../../09-IMPLEMENTATION_ROADMAP.md) ·
[10-TECHNOLOGY_STACK.md](../../10-TECHNOLOGY_STACK.md).

---

## مفتاح الحالة

| الرمز | المعنى |
|:---:|---|
| 🟢 **V1** | ضمن نطاق الإصدار 1 (مذكور صراحةً في الرؤية/الخارطة). |
| 🟡 **V1±** | متوافق مع نطاق V1 كتحسين، يُقرَّر أثناء التنفيذ. |
| 🔵 **Post-V1** | خارج V1 لكنه مرشّح قوي للإصدارات التالية. |
| 🔴 **Out** | خارج النطاق صراحةً في [01-PRODUCT_VISION.md](../../01-PRODUCT_VISION.md). |

مفتاح الوحدات (من [02-SYSTEM_ARCHITECTURE.md](../../02-SYSTEM_ARCHITECTURE.md)):
Project · Package · Service · Version · Config · Repository · Health · Repair · Logging.

---

## جدول المقابلة الشامل (Herd ← DevServer)

| ميزة Herd | نظير DevServer | الوحدة | الحالة | ملاحظة التفوّق |
|-----------|----------------|--------|:---:|----------------|
| مُثبِّت + خدمة helper مرتفعة دائمة | مُثبِّت + **رفع صلاحيات عند الطلب** (`DevServer.Elevation`) | Package | 🟢 V1 | لا خدمة نظام دائمة مرتفعة |
| حزمة واحدة (PHP+nginx+Node) | **حِزم عند الطلب** (Packages) | Package/Repository | 🟢 V1 | تثبيت المطلوب فقط |
| مواقع `.test` (Parking/Linking) | تسجيل مشاريع صريح + نطاقات محلية | Project/Service | 🟢 V1 | نموذج مشروع منظّم لا «ركن مجلدات» |
| عزل إصدار PHP لكل موقع | إدارة إصدارات عامة لأي أداة | Version | 🟢 V1 | ليست PHP فقط |
| إصدارات Node عبر nvm خارجي | إدارة Node ضمن نفس نظام الإصدارات | Version | 🟡 V1± | واجهة موحّدة بلا nvm خارجي |
| خدمات (MySQL/PG/Redis...) خلف Pro | **خدمات مجانية** موحّدة الإدارة | Service | 🟢 V1 | ميزة تنافسية مباشرة (مجاناً) |
| تعارض المنافذ يُدار يدوياً | **كشف وحلّ تعارض المنافذ تلقائياً** | Service/Health | 🟢 V1 | ألم رئيسي في الرؤية |
| صفحة استكشاف أخطاء | **نظام تشخيص + إصلاح** كامل | Health/Repair | 🟢 V1 | راجع [07](../../07-DIAGNOSTICS_AND_REPAIR.md) |
| `herd.yml` لتوحيد الفريق | إعلان مشروع + **قفل إصدارات** | Config | 🟢 V1 | راجع [17](../../17-PACKAGE_DECLARATION.md) |
| مستودع درايفرات PHP فقط | مستودع حِزم/قوالب عام | Repository | 🟢 V1 | ما وراء PHP |
| Log Viewer (PHP فقط) | عارض سجلات عام لأي أداة | Logging/Health | 🟡 V1± | بثّ حيّ + تصفية |
| HTTPS/TLS محلي | شهادات TLS محلية + CA شفّاف | Service/Config | 🔵 Post-V1 | استيراد شهادات مخصّصة (فجوة Herd) |
| مشاركة عبر أنفاق (Expose/ngrok) | تجريدة مزوّد أنفاق | Service | 🔵 Post-V1 | يتجاوز «محلي أولاً» لـ V1 |
| البريد المحلي (Mail, Pro) | خادم SMTP محلي + واجهة | Service | 🔵 Post-V1 | مجاناً لاحقاً |
| Dumps / Debug UI (Pro) | لوحة تصحيح | — | 🔵 Post-V1 | يعتمد على تكامل الأطر |
| Xdebug تلقائي (Pro) | تبديل Xdebug من الواجهة | Config/Package | 🔵 Post-V1 | خاص بـ PHP |
| Profiler SPX (macOS فقط) | مُحلّل أداء يعمل على **Windows** | — | 🔵 Post-V1 | فجوة واضحة نملؤها |
| Tinker / REPL | طرفية/REPL واعية بالسياق | Project | 🔵 Post-V1 | — |
| تكامل MCP للذكاء الاصطناعي | خادم MCP لإدارة البيئة | — | 🔴 Out | مستثنى في [01](../../01-PRODUCT_VISION.md) لـ V1 |
| تكامل Laravel Forge (سحابة) | — | — | 🔴 Out | نشر سحابي مستثنى |
| ملفات تعريف (ضمنية) | **Development Profiles** صريحة | Config/Project | 🟢 V1 | تجميع أدوات/خدمات لكل ملف |

---

## المميزات الأساسية للإصدار 1 (تفصيل)

### F1 — تثبيت الحِزم عند الطلب 🟢
**مقابل Herd**: حزمة واحدة ثابتة → **حِزم مستقلة قابلة للاختيار**.
- تثبيت/تحديث/إصلاح/إزالة لكل حزمة (Package Manager).
- المصدر: المستودع المحلي (Repository Manager).
- **تفوّق**: المستخدم يثبّت المطلوب فقط، لا حزمة كبيرة إجبارية.
- مرجع: [03-PACKAGE_SYSTEM.md](../../03-PACKAGE_SYSTEM.md) · الخارطة Phase 2.

### F2 — إدارة إصدارات موحّدة 🟢
**مقابل Herd**: عزل PHP لكل موقع + nvm منفصل → **نظام إصدارات واحد لأي أداة**.
- تثبيت نسخ متعددة، تبديل عام، عزل لكل مشروع، تراجع آمن.
- **تفوّق**: نموذج إصدارات واحد لا يقتصر على PHP/Node.
- الوحدة: Version Manager · مرجع: [10-TECHNOLOGY_STACK.md](../../10-TECHNOLOGY_STACK.md).

### F3 — إدارة الخدمات (مجاناً) 🟢
**مقابل Herd**: الخدمات خلف Pro → **خدمات مدمجة مجانية**.
- تشغيل/إيقاف/إعادة تشغيل لـ Apache/Nginx/MySQL/MariaDB/Redis... من واجهة واحدة.
- نُسخ متعددة بإصدارات وبورتات مختلفة.
- **تفوّق مزدوج**: مجاناً + إدارة منافذ ذكية (F4).
- الوحدة: Service Manager · مرجع: [02-SYSTEM_ARCHITECTURE.md](../../02-SYSTEM_ARCHITECTURE.md).

### F4 — إدارة المنافذ الذكية 🟢
**مقابل Herd**: لا حلّ تلقائي لتعارض المنافذ → **كشف واقتراح/حلّ تلقائي**.
- اكتشاف المنفذ المشغول، اقتراح بديل، تحديث إعداد الخدمة.
- **تفوّق**: يعالج أحد أكثر آلام البيئة المحلية شيوعاً.
- الوحدة: Service + Health.

### F5 — التشخيص والإصلاح 🟢
**مقابل Herd**: صفحة استكشاف أخطاء ثابتة → **نظام Diagnostics + Repair فعّال**.
- فحص البيئة، تقرير المشاكل، عمليات إصلاح مدعومة.
- الوحدة: Health Manager → Repair Manager.
- مرجع: [07-DIAGNOSTICS_AND_REPAIR.md](../../07-DIAGNOSTICS_AND_REPAIR.md) · الخارطة Phase 5.

### F6 — إعلان المشروع + قفل الإصدارات 🟢
**مقابل Herd**: `herd.yml` → **إعلان + lockfile قابل للنقل**.
- إعادة إنشاء البيئة بدقة على جهاز جديد (نفس الإصدارات والخدمات).
- الوحدة: Configuration Manager.
- مرجع: [17-PACKAGE_DECLARATION.md](../../17-PACKAGE_DECLARATION.md) · [05-CONFIGURATION_SYSTEM.md](../../05-CONFIGURATION_SYSTEM.md).

### F7 — ملفات تعريف التطوير (Profiles) 🟢
**مقابل Herd**: لا يوجد مكافئ صريح → **Profiles** تجمع أدوات/خدمات/إعدادات.
- تبديل سياق كامل بنقرة (مثلاً «Laravel Stack» مقابل «Node Stack»).
- الوحدة: Configuration + Project.
- مرجع: [01-PRODUCT_VISION.md](../../01-PRODUCT_VISION.md) (ضمن نطاق V1).

### F8 — رفع الصلاحيات عند الطلب 🟢
**مقابل Herd**: خدمة helper دائمة مرتفعة → **رفع معزول عند الحاجة فقط**.
- مكوّن `DevServer.Elevation` منفصل، يُستدعى للعمليات الحساسة فقط.
- **تفوّق أمني**: مساحة هجوم أقل، لا خدمة نظام دائمة.
- مرجع: [11-NON_FUNCTIONAL_REQUIREMENTS.md](../../11-NON_FUNCTIONAL_REQUIREMENTS.md).

---

## مرشّحات ما بعد الإصدار 1 (Post-V1)

مرتّبة حسب قيمة التفوّق التنافسي:

1. **مُحلّل أداء على Windows** — يملأ فجوة SPX (حصري macOS).
2. **HTTPS/TLS محلي + استيراد شهادات مخصّصة** — تحسين على Herd.
3. **البريد المحلي (SMTP)** — مجاناً مقابل Pro.
4. **لوحة تصحيح (Dumps/Logs/HTTP)** — بعد نضج تكامل الأطر.
5. **مشاركة عبر أنفاق** — عند تجاوز حدّ «محلي أولاً».
6. **REPL/طرفية واعية بالسياق**.

مستثناة صراحةً لـ V1 (من الرؤية): الذكاء الاصطناعي/MCP، النشر السحابي/Forge،
Docker، تعاون الفرق، Marketplace، Plugin SDK.

---

## قيود الالتزام (Guardrails)

- كل ميزة V1 يجب أن تنتمي لوحدة **واحدة** مسؤولة (لا تداخل مسؤوليات).
- منطق التقنيات المحدّدة (PHP/Node/...) يعيش في **الحِزم**، والـ Core يبقى محايداً
  ([02-SYSTEM_ARCHITECTURE.md](../../02-SYSTEM_ARCHITECTURE.md)).
- لا تُدخَل ميزة Post-V1/Out إلى الإصدار 1 (بند القبول في
  [09-IMPLEMENTATION_ROADMAP.md](../../09-IMPLEMENTATION_ROADMAP.md)).
- الواجهة WPF/MVVM؛ لا تقنيات ويب/هجينة ([10-TECHNOLOGY_STACK.md](../../10-TECHNOLOGY_STACK.md)).

---

## الخطوة التالية المقترحة

اختيار مميزات V1 (F1–F8) وتحويلها إلى بنود قابلة للتنفيذ في
[15-TASK_BOARD.md](15-TASK_BOARD.md)، بترتيب مراحل الخارطة (Phase 2 → 5).

*مسودة مشتقة من التحليل التنافسي؛ تخضع لموافقتك قبل ترقيتها إلى LOCKED.*
