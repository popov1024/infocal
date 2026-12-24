// ── Гейт выборочного запуска джобов: ScrapeSchedule:OnlyJobs (пусто = все джобы) ──
// Значение читается в ConfigureServices и используется при регистрации джобов и стартовом триггере
string[] onlyJobs = [];

bool JobEnabled(string key) =>
    onlyJobs.Length == 0 || onlyJobs.Contains(key, StringComparer.OrdinalIgnoreCase);

string[] allJobKeys =
[
    "GomelMassSkatingJob",
    "WowQuizJob",
    "SmuziQuizJob",
    "UmaparkQuizJob",
    "MozgoBoynyaJob",
    "VkImageScheduleJob"
];

var host = Host.CreateDefaultBuilder(args)
    .ConfigureServices((ctx, services) =>
    {
        var cfg = ctx.Configuration;

        onlyJobs = (cfg["ScrapeSchedule:OnlyJobs"] ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        // ── HTTP clients ──
        services.AddHttpClient<CalendarApiClient>(client =>
        {
            client.BaseAddress = new Uri(cfg["CalendarApi:BaseUrl"] ?? "http://localhost:5223");
            client.DefaultRequestHeaders.Add("X-Api-Key", cfg["INFOCAL_API_KEY"] ?? "dev-key-change-me");
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddHttpClient("VkImages", client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Infocal.Scraper/1.0");
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        services.AddHttpClient<GomelMassSkatingScraperService>(client =>
        {
            client.BaseAddress = new Uri("https://gomel.hockey.by");
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Infocal.Scraper/1.0");
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddHttpClient<WowQuizScraperService>(client =>
        {
            client.BaseAddress = new Uri("https://api.etowow.ru");
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Infocal.Scraper/1.0");
            client.DefaultRequestHeaders.Referrer = new Uri("https://gomel.wowquiz.ru/schedule");
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        // ── VK + Vision services ──
        services.AddHttpClient<VkScraperService>(client =>
        {
            client.BaseAddress = new Uri("https://api.vk.com");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddHttpClient<VisionService>(client =>
        {
            client.BaseAddress = new Uri("https://api.deepseek.com");
            client.Timeout = TimeSpan.FromSeconds(60);
        });

        // Разбор текстовых постов VK: своего HttpClient нет, ходит через VkScraperService
        services.AddTransient<UmaparkQuizScraperService>();

        services.AddHttpClient<MozgoBoynyaScraperService>(client =>
        {
            // BaseAddress is overridden per-request (uses the city URL from config)
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddHttpClient<SmuziQuizScraperService>(client =>
        {
            // Адреса страницы и API берутся из конфига SmuziQuiz
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Infocal.Scraper/1.0");
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        // ── Синхронизация с Calendar ──
        services.AddTransient<ScheduleSync>();
        services.AddTransient<VkImageScheduleSyncService>();

        // ── Quartz ──
        var aggressiveCron = cfg["ScrapeSchedule:AggressiveCron"] ?? "0 */30 * ? * SAT,SUN,MON";
        var lazyCron = cfg["ScrapeSchedule:LazyCron"] ?? "0 0 10 ? * TUE,WED,THU,FRI";
        var dailyCron = cfg["ScrapeSchedule:DailyCron"] ?? "0 0 9 * * ?";

        services.AddQuartz(q =>
        {
            void AddDailyJob<TJob>(string name, string description) where TJob : class, IJob
            {
                if (!JobEnabled(name)) return;

                var key = new JobKey(name);
                q.AddJob<TJob>(opts => opts.WithIdentity(key));
                q.AddTrigger(opts => opts
                    .ForJob(key)
                    .WithIdentity($"{name}Trigger")
                    .WithCronSchedule(dailyCron)
                    .WithDescription(description));
            }

            // ── Gomel Mass Skating ──
            if (JobEnabled("GomelMassSkatingJob"))
            {
                var skatingKey = new JobKey("GomelMassSkatingJob");
                q.AddJob<GomelMassSkatingJob>(opts => opts.WithIdentity(skatingKey));

                q.AddTrigger(opts => opts
                    .ForJob(skatingKey)
                    .WithIdentity("GomelAggressiveTrigger")
                    .WithCronSchedule(aggressiveCron)
                    .WithDescription("Сб–Пн: каждые 30 мин — ждём новое расписание"));

                q.AddTrigger(opts => opts
                    .ForJob(skatingKey)
                    .WithIdentity("GomelLazyTrigger")
                    .WithCronSchedule(lazyCron)
                    .WithDescription("Вт–Пт: раз в день — проверка на случай изменений"));
            }

            AddDailyJob<WowQuizJob>("WowQuizJob", "Ежедневно в 9:00 — проверка расписания квизов");
            AddDailyJob<SmuziQuizJob>("SmuziQuizJob", "Ежедневно в 9:00 — проверка расписания квизов Смузи");
            AddDailyJob<UmaparkQuizJob>("UmaparkQuizJob", "Ежедневно в 9:00 — проверка расписания квизов УмаПарк");
            AddDailyJob<MozgoBoynyaJob>("MozgoBoynyaJob", "Ежедневно в 9:00 — проверка расписания Мозгобойни");
            AddDailyJob<VkImageScheduleJob>("VkImageScheduleJob", "Ежедневно в 9:00 — сканирование VK-расписаний через DeepSeek");
        });

        services.AddQuartzHostedService(opts =>
        {
            opts.WaitForJobsToComplete = true;
            opts.AwaitApplicationStarted = true;
        });
    })
    .Build();

var logger = host.Services.GetRequiredService<ILogger<Program>>();
var config = host.Services.GetRequiredService<IConfiguration>();

logger.LogInformation("🚀 Infocal.Scraper Worker запущен");
logger.LogInformation("   🔄 Агрессивный режим: {Cron}", config["ScrapeSchedule:AggressiveCron"]);
logger.LogInformation("   💤 Обычный режим:     {Cron}", config["ScrapeSchedule:LazyCron"]);

// ── Первый запуск сразу при старте, только после готовности Calendar ──
if (allJobKeys.Any(JobEnabled))
{
    var timeoutSeconds = int.TryParse(config["CalendarApi:StartupTimeoutSeconds"], out var parsed)
        ? parsed
        : 60;
    var calendarApi = host.Services.GetRequiredService<CalendarApiClient>();

    if (await calendarApi.WaitUntilReadyAsync(TimeSpan.FromSeconds(timeoutSeconds)))
    {
        var schedulerFactory = host.Services.GetRequiredService<ISchedulerFactory>();
        var scheduler = await schedulerFactory.GetScheduler();
        foreach (var jobKey in allJobKeys.Where(JobEnabled))
            await scheduler.TriggerJob(new JobKey(jobKey));
    }
    else
    {
        logger.LogWarning(
            "⚠️ Calendar не готов за {Timeout} с — стартовые триггеры пропущены, джобы сработают по расписанию",
            timeoutSeconds);
    }
}

await host.RunAsync();
