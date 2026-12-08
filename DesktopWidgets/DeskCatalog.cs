using Dockhaven.DesktopWidgets.Kinds;
using static Dockhaven.DesktopWidgets.DeskSize;

namespace Dockhaven.DesktopWidgets;

/// <summary>Every desktop widget kind with its names, sizes and factory.</summary>
internal static class DeskCatalog
{
    public static readonly IReadOnlyList<DeskKind> All =
    [
        new("bigclock", DeskCategory.Time, "Büyük saat", "Big clock", "Duvar kâğıdının üstünde kocaman saat, tarih ve gün; kartsız.", "A huge clock, date and weekday right on the wallpaper; no card.", "ساعة كبيرة", "الساعة والتاريخ ويوم الأسبوع بحجم كبير على خلفية الشاشة مباشرة.",
            [Medium, Large, Hero], Hero, () => new BigClockWidget()),
        new("clock", DeskCategory.Time, "Dijital saat", "Digital clock", "Saat, gün ve tarih; orta boyda hava durumu da var.", "Time, weekday and date; the medium size adds the weather.", "ساعة رقمية", "الوقت واليوم والتاريخ، ويضيف الحجم المتوسط حالة الطقس.",
            [Mini, Small, Strip, Medium, Tall], Small, () => new DigitalClockWidget()),
        new("analog", DeskCategory.Time, "Analog saat", "Analog clock", "Akrep, yelkovan ve saniye; açık ya da koyu kadran.", "Hour, minute and second hands; light or dark face.", "ساعة بعقارب", "عقارب للساعات والدقائق والثواني، مع واجهة فاتحة أو داكنة.",
            [Small, Large], Small, () => new AnalogClockWidget()),
        new("flip", DeskCategory.Time, "Rakam kartları", "Flip clock", "Saat ve dakika büyük kartlarda.", "Hours and minutes on large tiles.", "ساعة ببطاقات قلّابة", "عرض الساعات والدقائق على بطاقات كبيرة.",
            [Strip, Medium], Strip, () => new FlipClockWidget()),
        new("date", DeskCategory.Time, "Tarih", "Date", "Takvim yaprağı gibi bugünün tarihi.", "Today's date like a calendar page.", "التاريخ", "تاريخ اليوم على هيئة ورقة تقويم.",
            [Mini, Small, Strip], Small, () => new DateWidget()),
        new("calendar", DeskCategory.Time, "Takvim", "Calendar", "Bu hafta, ay görünümü ve iCal takviminizdeki etkinlikler.", "This week, the month and events from your iCal calendar.", "التقويم", "عرض الأسبوع والشهر وأحداث تقويم iCal.",
            [Small, Strip, Medium, Large, Tall], Medium, () => new CalendarDeskWidget()),
        new("progress", DeskCategory.Time, "Yıl ilerlemesi", "Year progress", "Yılın, ayın, haftanın ya da günün ne kadarı geçti.", "How much of the year, month, week or day has passed.", "تقدّم السنة", "المدة المنقضية من السنة أو الشهر أو الأسبوع أو اليوم.",
            [Small, Strip, Medium], Strip, () => new ProgressWidget()),
        new("worldclock", DeskCategory.Time, "Dünya saati", "World clock", "Üç şehrin saati ve farkı.", "Three cities' time and offset.", "الساعة العالمية", "وقت ثلاث مدن وفارق التوقيت.",
            [Small, Strip, Medium, Tall], Strip, () => new WorldClockDeskWidget()),
        new("timer", DeskCategory.Time, "Zamanlayıcı", "Timer", "Geri sayım; süre dolunca haber verir.", "Countdown that tells you when time is up.", "المؤقّت", "عد تنازلي ينبهك عند انتهاء الوقت.",
            [Mini, Small, Strip], Strip, () => new TimerWidget()),
        new("stopwatch", DeskCategory.Time, "Kronometre", "Stopwatch", "Saniyenin onda biri hassasiyetinde.", "Down to a tenth of a second.", "ساعة الإيقاف", "بدقة عُشر الثانية.",
            [Mini, Strip], Strip, () => new StopwatchWidget()),

        new("weather", DeskCategory.Weather, "Hava durumu", "Weather", "Şu an, saatlik ve günlük tahmin (Ayarlar'daki şehir).", "Now, hourly and daily forecast (city from Settings).", "الطقس", "الحالة الحالية وتوقّعات الساعة واليوم للمدينة المحددة في الإعدادات.",
            [Mini, Small, Strip, Medium, Large, Tall], Medium, () => new WeatherDeskWidget()),
        new("sun", DeskCategory.Weather, "Gün doğumu ve batımı", "Sunrise & sunset", "Güneşin gökyüzündeki yeri ve gün uzunluğu.", "The sun's place in the sky and day length.", "الشروق والغروب", "موضع الشمس في السماء وطول النهار.",
            [Small, Strip], Strip, () => new SunWidget()),
        new("wind", DeskCategory.Weather, "Rüzgâr", "Wind", "Rüzgâr hızı, hamle ve yön pusulası.", "Wind speed, gusts and a direction compass.", "الرياح", "سرعة الرياح وهبّاتها وبوصلة الاتجاه.",
            [Small, Strip], Strip, () => new WindWidget()),

        new("cpu", DeskCategory.System, "İşlemci", "CPU", "İşlemci yükü halka ya da canlı grafik olarak.", "CPU load as a ring or a live graph.", "المعالج", "استخدام المعالج في حلقة أو مخطط مباشر.",
            [Mini, Small, Strip, Medium, Tall], Strip, () => new MetricWidget(Metric.Cpu)),
        new("ram", DeskCategory.System, "Bellek", "Memory", "Kullanılan RAM.", "Memory in use.", "الذاكرة", "مساحة الذاكرة المستخدمة.",
            [Mini, Small, Strip], Mini, () => new MetricWidget(Metric.Ram)),
        new("disk", DeskCategory.System, "Disk", "Disk", "Sistem diskinin doluluğu ve boş alan.", "System drive usage and free space.", "القرص", "المساحة المستخدمة والمتاحة على قرص النظام.",
            [Mini, Small, Strip], Mini, () => new MetricWidget(Metric.Disk)),
        new("battery", DeskCategory.System, "Pil", "Battery", "Pil yüzdesi, şarj durumu ve kalan süre.", "Battery level, charging and time left.", "البطارية", "مستوى البطارية والشحن والوقت المتبقي.",
            [Mini, Small, Strip], Mini, () => new MetricWidget(Metric.Battery)),
        new("devicebattery", DeskCategory.System, "Cihaz pilleri", "Device batteries", "Bağlı fare, klavye ve kulaklığın pil seviyesi (Bluetooth).", "Battery of the connected mouse, keyboard and headphones (Bluetooth).", "بطاريات الأجهزة", "مستوى شحن الفأرة ولوحة المفاتيح وسماعات البلوتوث المتصلة.",
            [Mini, Small, Strip, Medium, Tall], Small, () => new DeviceBatteryWidget()),
        new("network", DeskCategory.System, "Ağ hızı", "Network", "İndirme ve yükleme hızı, canlı grafik.", "Download and upload speed with a live graph.", "الشبكة", "سرعة التنزيل والرفع في مخطط مباشر.",
            [Mini, Strip, Medium], Strip, () => new NetworkWidget()),

        new("music", DeskCategory.Media, "Müzik", "Music", "Çalan şarkı, kapak ve kontroller (Spotify, tarayıcı…).", "Now playing, artwork and controls (Spotify, browsers…).", "الموسيقى", "المقطع الحالي وصورة الألبوم وأزرار التحكم، مثل Spotify والمتصفحات.",
            [Mini, Small, Strip, Medium, Large, Tall], Strip, () => new MusicWidget()),
        new("sound", DeskCategory.Media, "Ses", "Sound", "Ses düzeyi ve sessize alma.", "Volume level and mute.", "الصوت", "مستوى الصوت والتحكم في كتمه.",
            [Mini, Strip], Strip, () => new SoundWidget()),

        new("todo", DeskCategory.Productivity, "Yapılacaklar", "To-do", "Üst çubuktaki listeyle aynı; işaretle, ekle, sil.", "Same list as the bar; check, add, remove.", "المهام", "قائمة مهام الشريط نفسها مع خيارات الإضافة والإنجاز والإزالة.",
            [Strip, Small, Medium, Large, Tall], Small, () => new TodoDeskWidget()),
        new("notes", DeskCategory.Productivity, "Not", "Note", "Yapışkan not; yazdığınız saklanır.", "Sticky note; your text is kept.", "ملاحظة", "ملاحظة لاصقة تحفظ ما تكتبه.",
            [Small, Medium, Large, Tall], Small, () => new NotesWidget()),
        new("focus", DeskCategory.Productivity, "Odak (Pomodoro)", "Focus (Pomodoro)", "Üst çubuktaki odak sayacıyla aynı; 5 dk mola, 4 turda uzun mola.", "Same timer as the bar; 5 min breaks, a long one every 4 rounds.", "التركيز (بومودورو)", "مؤقّت الشريط نفسه مع استراحات من 5 دقائق واستراحة طويلة كل 4 جولات.",
            [Small, Strip], Strip, () => new FocusDeskWidget()),
        new("reminder", DeskCategory.Productivity, "Hatırlatıcı", "Reminder", "Su iç, mola ver, gözlerini dinlendir… belirli aralıklarla.", "Drink water, take a break, rest your eyes… on a schedule.", "التذكير", "تذكيرات دورية بشرب الماء أو أخذ استراحة أو إراحة عينيك.",
            [Small, Strip], Strip, () => new ReminderWidget()),

        new("claude", DeskCategory.Ai, "Claude", "Claude", "Claude kullanım sınırları (oturum ve haftalık) ve ne zaman yenileneceği; simgesi uygulamayı açar.", "Claude usage limits (session and weekly) and when they reset; the icon opens the app.", "Claude", "حدود استخدام Claude للجلسة والأسبوع وموعد تجديدها. تفتح الأيقونة التطبيق.",
            [Mini, Small, Strip, Medium, Tall], Strip, () => new AiAssistantWidget(AiAssistant.Claude)),
        new("codex", DeskCategory.Ai, "Codex", "Codex", "Codex (ChatGPT) kullanım sınırları ve ne zaman yenileneceği; simgesi uygulamayı açar.", "Codex (ChatGPT) usage limits and when they reset; the icon opens the app.", "Codex", "حدود استخدام Codex (ChatGPT) وموعد تجديدها. تفتح الأيقونة التطبيق.",
            [Mini, Small, Strip, Medium, Tall], Strip, () => new AiAssistantWidget(AiAssistant.Codex)),
        new("gemini", DeskCategory.Ai, "Gemini", "Gemini", "Gemini (Antigravity) 5 saatlik kullanım sınırları ve ne zaman yenileneceği; simgesi uygulamayı açar.", "Gemini (Antigravity) five-hour usage limits and when they reset; the icon opens the app.", "Gemini", "حدود استخدام Gemini (Antigravity) لخمس ساعات وموعد تجديدها. تفتح الأيقونة التطبيق.",
            [Mini, Small, Strip, Medium, Tall], Strip, () => new AiAssistantWidget(AiAssistant.Gemini)),
        new("opencode", DeskCategory.Ai, "OpenCode", "OpenCode", "OpenCode Go sınırları: 5 saatlik, haftalık ve aylık; simgesi uygulamayı açar.", "OpenCode Go limits: five-hour, weekly and monthly; the icon opens the app.", "OpenCode", "حدود OpenCode Go لخمس ساعات وأسبوع وشهر. تفتح الأيقونة التطبيق.",
            [Mini, Small, Strip, Medium, Tall], Strip, () => new AiAssistantWidget(AiAssistant.OpenCode)),

        new("apps", DeskCategory.Tools, "Uygulamalar", "Apps", "Sık kullandığınız uygulamalar tek tıkla.", "Your favourite apps one click away.", "التطبيقات", "تطبيقاتك المفضّلة بنقرة واحدة.",
            [Mini, Small, Strip, Medium, Large, Tall], Small, () => new AppsWidget()),
        new("actions", DeskCategory.Tools, "Hızlı eylemler", "Quick actions", "Ekran alıntısı, pano, emoji, hesap makinesi, kilit…", "Screenshot, clipboard, emoji, calculator, lock…", "إجراءات سريعة", "لقطة الشاشة والحافظة والرموز التعبيرية والآلة الحاسبة وقفل الشاشة.",
            [Mini, Small, Strip, Medium, Tall], Strip, () => new ActionsWidget()),
        new("toggles", DeskCategory.Tools, "Hızlı ayarlar", "Quick settings", "Wi-Fi, Bluetooth, gece ışığı, bildirimler.", "Wi-Fi, Bluetooth, night light, notifications.", "إعدادات سريعة", "الواي فاي والبلوتوث والإضاءة الليلية والإشعارات.",
            [Small, Strip, Tall], Strip, () => new TogglesWidget()),
        new("websearch", DeskCategory.Tools, "Web'de ara", "Web search", "Yazıp Enter'a basın; varsayılan tarayıcıda açılır.", "Type and press Enter; opens in your browser.", "بحث الويب", "اكتب واضغط Enter لفتح البحث في متصفحك.",
            [Strip], Strip, () => new SearchBoxWidget(true)),
        new("filesearch", DeskCategory.Tools, "Windows’ta ara", "Windows search", "Kullanıcı klasörünüzde Windows aramasıyla.", "Windows search in your user folder.", "بحث Windows", "ابحث في مجلد المستخدم بواسطة بحث Windows.",
            [Strip], Strip, () => new SearchBoxWidget(false)),
        new("emoji", DeskCategory.Tools, "Emoji", "Emoji", "Sık kullanılan emojiler; tıklayınca kopyalanır.", "Favourite emoji; click to copy.", "الرموز التعبيرية", "انقر لنسخ رمز تعبيري من المفضّلة.",
            [Small, Strip], Strip, () => new EmojiWidget()),
        new("colors", DeskCategory.Tools, "Renkler", "Colors", "Ekrandan renk seçin; tıklayınca kodu kopyalanır.", "Pick colors on screen; click to copy the code.", "الألوان", "اختر لونًا من الشاشة وانقر لنسخ رمزه.",
            [Small, Strip], Small, () => new ColorsDeskWidget()),
        new("currency", DeskCategory.Tools, "Döviz çevirici", "Currency", "Avrupa Merkez Bankası kurlarıyla çeviri.", "Conversion with European Central Bank rates.", "محوّل العملات", "تحويل العملات بأسعار البنك المركزي الأوروبي.",
            [Small, Strip], Strip, () => new CurrencyWidget()),
    ];

    public static DeskKind? Find(string id) => All.FirstOrDefault(k => k.Id == id);
}
