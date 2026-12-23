using Infocal.Contracts;

namespace Infocal.Admin;

/// <summary>HTML-страницы админки. Все пользовательские данные экранируются.</summary>
public static class Pages
{
    private static readonly HtmlEncoder Html = HtmlEncoder.Default;

    private static string Attr(string? value) => Html.Encode(value ?? "");

    public static string BuildListPage(IReadOnlyList<EventResponse> events)
    {
        var sb = new StringBuilder();
        PageStart(sb, "События");
        sb.AppendLine("<h1>📅 Управление событиями</h1>");
        sb.AppendLine("<a class='btn' href='/create' style='background:#1565C0;margin-bottom:1rem;'>+ Новое событие</a>");

        var grouped = events.OrderBy(e => e.Start).GroupBy(e => e.CityDescription ?? "—");

        foreach (var city in grouped)
        {
            sb.AppendLine($"<h2>🏙️ {Html.Encode(city.Key)}</h2>");
            sb.AppendLine("<table class='event-table'>");
            sb.AppendLine("<tr><th>Дата</th><th>Описание</th><th>Место</th><th>Категория</th><th></th></tr>");

            foreach (var ev in city)
            {
                sb.AppendLine("<tr>");
                sb.AppendLine($"<td>{ev.Start:dd.MM.yyyy HH:mm}</td>");
                sb.AppendLine($"<td>{Html.Encode(ev.Summary)}</td>");
                sb.AppendLine($"<td>{Html.Encode(ev.Description)}</td>");
                sb.AppendLine($"<td><span class='cat-tag'>{Html.Encode(ev.CategoryDescription ?? ev.Category)}</span></td>");
                sb.AppendLine("<td class='actions'>");
                sb.AppendLine($"<a href='/{ev.Id}/edit' class='btn-sm'>✏️</a>");
                sb.AppendLine($"<form method='post' action='/{ev.Id}/delete' style='display:inline' onsubmit='return confirm(\"Удалить?\")'><button class='btn-sm btn-del'>🗑️</button></form>");
                sb.AppendLine("</td></tr>");
            }
            sb.AppendLine("</table>");
        }

        PageEnd(sb);
        return sb.ToString();
    }

    public static string BuildFormPage(
        EventResponse? ev, IReadOnlyList<CategoryDto> cats, IReadOnlyList<CityDto> cities, IReadOnlyList<TypeDto> types)
    {
        var isNew = ev is null;
        var id = ev?.Id.ToString() ?? "";
        var title = isNew ? "Новое событие" : "Редактирование";

        var sb = new StringBuilder();
        PageStart(sb, title);
        sb.AppendLine($"<h1>{title}</h1>");
        sb.AppendLine($"<form method='post' action='/{(isNew ? "create" : $"{id}/edit")}' class='form'>");

        Input(sb, "Название", "summary", ev?.Summary ?? "", true);
        Input(sb, "Описание", "description", ev?.Description ?? "");
        Input(sb, "Адрес", "address", ev?.Address ?? "");

        sb.AppendLine("<label>Тип</label><select name='type'>");
        sb.AppendLine("<option value=''>—</option>");
        foreach (var t in types)
        {
            var sel = t.Slug == ev?.Type ? "selected" : "";
            var catName = cats.FirstOrDefault(c => c.Slug == t.CategorySlug)?.Name ?? "";
            var label = string.IsNullOrEmpty(catName) ? t.Name : $"{t.Name} ({catName})";
            sb.AppendLine($"<option value='{Attr(t.Slug)}' {sel}>{Html.Encode(label)}</option>");
        }
        sb.AppendLine("</select>");

        sb.AppendLine("<label>Категория</label><select name='category'>");
        foreach (var cat in cats)
        {
            var sel = cat.Slug == ev?.Category ? "selected" : "";
            sb.AppendLine($"<option value='{Attr(cat.Slug)}' {sel}>{Html.Encode(cat.Name)}</option>");
        }
        sb.AppendLine("</select>");

        sb.AppendLine("<label>Город</label><select name='city'>");
        foreach (var city in cities)
        {
            var sel = city.Slug == ev?.City ? "selected" : "";
            sb.AppendLine($"<option value='{Attr(city.Slug)}' {sel}>{Html.Encode(city.Name)}</option>");
        }
        sb.AppendLine("</select>");

        Input(sb, "Начало", "start", ev?.Start.ToString("yyyy-MM-ddTHH:mm") ?? "", true, "datetime-local");
        Input(sb, "Окончание", "end", ev?.End.ToString("yyyy-MM-ddTHH:mm") ?? "", true, "datetime-local");
        sb.AppendLine("<label style='display:flex;align-items:center;gap:0.5rem;margin-top:1rem;'>");
        sb.AppendLine($"<input type='checkbox' name='isAllDay' value='true' {(ev?.IsAllDay == true ? "checked" : "")} style='width:auto;margin:0;'> Весь день");
        sb.AppendLine("</label>");
        Input(sb, "Source URL", "sourceUrl", ev?.SourceUrl ?? "");

        sb.AppendLine("<div class='form-actions'>");
        sb.AppendLine("<button type='submit' class='btn' style='background:#1565C0;'>Сохранить</button>");
        sb.AppendLine("<a href='/' class='btn' style='background:#888;'>Отмена</a>");
        sb.AppendLine("</div></form>");

        PageEnd(sb);
        return sb.ToString();
    }

    public static string BuildCatListPage(IReadOnlyList<CategoryDto> cats)
    {
        var sb = new StringBuilder();
        PageStart(sb, "Категории");
        sb.AppendLine("<h1>🏷️ Категории</h1>");

        sb.AppendLine("<table><tr><th>Slug</th><th>Название</th><th>Иконка</th><th>Цвет</th><th></th></tr>");
        foreach (var c in cats)
        {
            sb.AppendLine("<tr>");
            sb.AppendLine($"<td>{Html.Encode(c.Slug)}</td>");
            sb.AppendLine($"<td>{Html.Encode(c.Name)}</td>");
            sb.AppendLine($"<td>{Attr(c.Icon)}</td>");
            sb.AppendLine($"<td><span style='display:inline-block;width:20px;height:20px;border-radius:50%;background:{Attr(c.Color)};vertical-align:middle;'></span> {Attr(c.Color)}</td>");
            sb.AppendLine($"<td class='actions'><form method='post' action='/categories/{Uri.EscapeDataString(c.Slug)}/delete' style='display:inline' onsubmit='return confirm(\"Удалить {Attr(c.Name)}?\")'><button class='btn-sm btn-del'>🗑️</button></form></td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</table>");

        sb.AppendLine("<h2 style='margin-top:1.5rem;'>+ Добавить категорию</h2>");
        sb.AppendLine("<form method='post' action='/categories' class='form'>");
        Input(sb, "Slug (латиница)", "slug", "", true);
        Input(sb, "Название", "name", "", true);
        Input(sb, "Иконка (emoji)", "icon", "");
        Input(sb, "Цвет (#HEX)", "color", "#1565C0");
        sb.AppendLine("<div class='form-actions'><button type='submit' class='btn' style='background:#1565C0;'>Добавить</button></div>");
        sb.AppendLine("</form>");

        PageEnd(sb);
        return sb.ToString();
    }

    public static string BuildCityListPage(IReadOnlyList<CityDto> cities)
    {
        var sb = new StringBuilder();
        PageStart(sb, "Города");
        sb.AppendLine("<h1>🏙️ Города</h1>");

        sb.AppendLine("<table><tr><th>Slug</th><th>Название</th><th></th></tr>");
        foreach (var c in cities)
        {
            sb.AppendLine("<tr>");
            sb.AppendLine($"<td>{Html.Encode(c.Slug)}</td>");
            sb.AppendLine($"<td>{Html.Encode(c.Name)}</td>");
            sb.AppendLine($"<td class='actions'><form method='post' action='/cities/{Uri.EscapeDataString(c.Slug)}/delete' style='display:inline' onsubmit='return confirm(\"Удалить {Attr(c.Name)}?\")'><button class='btn-sm btn-del'>🗑️</button></form></td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</table>");

        sb.AppendLine("<h2 style='margin-top:1.5rem;'>+ Добавить город</h2>");
        sb.AppendLine("<form method='post' action='/cities' class='form'>");
        Input(sb, "Slug (латиница)", "slug", "", true);
        Input(sb, "Название", "name", "", true);
        sb.AppendLine("<div class='form-actions'><button type='submit' class='btn' style='background:#1565C0;'>Добавить</button></div>");
        sb.AppendLine("</form>");

        PageEnd(sb);
        return sb.ToString();
    }

    public static string BuildTypeListPage(IReadOnlyList<TypeDto> types, IReadOnlyList<CategoryDto> cats)
    {
        var sb = new StringBuilder();
        PageStart(sb, "Типы");
        sb.AppendLine("<h1>📌 Типы</h1>");

        sb.AppendLine("<table><tr><th>Slug</th><th>Название</th><th>Категория</th><th></th></tr>");
        foreach (var t in types)
        {
            var catName = cats.FirstOrDefault(c => c.Slug == t.CategorySlug)?.Name ?? t.CategorySlug;
            sb.AppendLine("<tr>");
            sb.AppendLine($"<td>{Html.Encode(t.Slug)}</td>");
            sb.AppendLine($"<td>{Html.Encode(t.Name)}</td>");
            sb.AppendLine($"<td>{Html.Encode(catName)}</td>");
            sb.AppendLine($"<td class='actions'><form method='post' action='/types/{Uri.EscapeDataString(t.Slug)}/delete' style='display:inline' onsubmit='return confirm(\"Удалить {Attr(t.Name)}?\")'><button class='btn-sm btn-del'>🗑️</button></form></td>");
            sb.AppendLine("</tr>");
        }
        sb.AppendLine("</table>");

        sb.AppendLine("<h2 style='margin-top:1.5rem;'>+ Добавить тип</h2>");
        sb.AppendLine("<form method='post' action='/types' class='form'>");
        Input(sb, "Slug (латиница)", "slug", "", true);
        Input(sb, "Название", "name", "", true);
        sb.AppendLine("<label>Категория</label><select name='categorySlug'>");
        sb.AppendLine("<option value=''>—</option>");
        foreach (var cat in cats)
        {
            sb.AppendLine($"<option value='{Attr(cat.Slug)}'>{Html.Encode(cat.Name)}</option>");
        }
        sb.AppendLine("</select>");
        sb.AppendLine("<div class='form-actions'><button type='submit' class='btn' style='background:#1565C0;'>Добавить</button></div>");
        sb.AppendLine("</form>");

        PageEnd(sb);
        return sb.ToString();
    }

    public static string BuildErrorPage(string message)
    {
        var sb = new StringBuilder();
        PageStart(sb, "Ошибка");
        sb.AppendLine("<h1>Ошибка</h1>");
        sb.AppendLine($"<p class='card'>{Html.Encode(message)}</p>");
        sb.AppendLine("<p><a href='/'>На главную</a></p>");
        PageEnd(sb);
        return sb.ToString();
    }

    private static void Input(StringBuilder sb, string label, string name, string value, bool required = false, string type = "text")
    {
        var req = required ? "required" : "";
        sb.AppendLine($"<label>{label}</label>");
        sb.AppendLine($"<input type='{type}' name='{name}' value='{Attr(value)}' {req}>");
    }

    private static void PageStart(StringBuilder sb, string title)
    {
        sb.AppendLine("<!DOCTYPE html><html lang='ru'><head><meta charset='utf-8'><meta name='viewport' content='width=device-width,initial-scale=1'>");
        sb.AppendLine($"<title>Админ — {Html.Encode(title)}</title>");
        sb.AppendLine("<style>");
        sb.AppendLine("*{box-sizing:border-box;margin:0;padding:0}");
        sb.AppendLine("body{font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',sans-serif;background:#f0f4f8;color:#1a1a2e;padding:2rem;max-width:900px;margin:auto}");
        sb.AppendLine("h1{font-size:1.6rem;margin-bottom:1rem}");
        sb.AppendLine("h2{font-size:1.2rem;margin:1.5rem 0 0.5rem}");
        sb.AppendLine(".btn{display:inline-block;padding:0.5rem 1.2rem;color:#fff;border-radius:8px;text-decoration:none;font-weight:600;font-size:0.9rem;border:none;cursor:pointer}");
        sb.AppendLine(".btn-sm{display:inline-block;padding:0.3rem 0.6rem;color:#fff;border-radius:6px;text-decoration:none;font-weight:600;font-size:0.85rem;background:#1565C0;border:none;cursor:pointer}");
        sb.AppendLine(".btn-del{background:#C62828}");
        sb.AppendLine("table{border-collapse:collapse;width:100%;background:#fff;border-radius:8px;overflow:hidden;box-shadow:0 2px 8px rgba(0,0,0,.06)}");
        sb.AppendLine("th,td{padding:0.6rem 0.8rem;text-align:left;font-size:0.9rem;border-bottom:1px solid #eee}");
        sb.AppendLine("th{background:#f5f5f5;font-weight:600}");
        sb.AppendLine("td.actions{white-space:nowrap}");
        sb.AppendLine(".cat-tag{background:#E3F2FD;color:#1565C0;padding:0.1rem 0.5rem;border-radius:10px;font-size:0.8rem}");
        sb.AppendLine(".form{background:#fff;padding:1.5rem;border-radius:12px;box-shadow:0 2px 8px rgba(0,0,0,.06)}");
        sb.AppendLine(".card{background:#fff;padding:1.5rem;border-radius:12px;box-shadow:0 2px 8px rgba(0,0,0,.06)}");
        sb.AppendLine(".form label{display:block;margin-top:1rem;font-weight:600;font-size:0.9rem}");
        sb.AppendLine(".form input,.form select{display:block;width:100%;padding:0.5rem;margin-top:0.25rem;border:1px solid #ddd;border-radius:6px;font-size:0.9rem}");
        sb.AppendLine(".form-actions{display:flex;gap:0.5rem;margin-top:1.5rem}");
        sb.AppendLine("</style></head><body>");
        sb.AppendLine("<nav style='margin-bottom:1.5rem;display:flex;gap:1rem;'><a href='/'>📅 События</a> · <a href='/categories'>🏷️ Категории</a> · <a href='/types'>📌 Типы</a> · <a href='/cities'>🏙️ Города</a></nav>");
    }

    private static void PageEnd(StringBuilder sb) => sb.AppendLine("</body></html>");
}
