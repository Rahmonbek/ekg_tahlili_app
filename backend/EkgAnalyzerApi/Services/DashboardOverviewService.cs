using EkgAnalyzerApi.Constants;
using EkgAnalyzerApi.Data;
using EkgAnalyzerApi.Services.LabStatistics;
using Microsoft.EntityFrameworkCore;

namespace EkgAnalyzerApi.Services;

/// <summary>
/// Bosh sahifa (login qilgandan keyingi birinchi sahifa) uchun TO'LIQ
/// statistika: jami/bugun/shu oy, tahlil turlari, AI jiddiyligi, holatlar,
/// oylar bo'yicha dinamika, oxirgi va xavfli natijalar, xodimlar faolligi.
///
/// Qamrov roldan olinadi va tahlil RO'YXATLARI bilan bir xil (CLAUDE.md
/// «Rol tizimi») — bosh sahifadagi son ro'yxatdagi songa teng bo'lishi kerak:
/// <list type="bullet">
/// <item>Admin / Direktor — klinikaning barcha tahlillari;</item>
/// <item>Shifokor — o'zi yuklagan YOKI o'ziga biriktirilgan tahlillar;</item>
/// <item>Hamshira — faqat o'zi yuklagan tahlillar.</item>
/// </list>
///
/// "Bugun" va "shu oy" — YUKLANGAN vaqt (<c>created_at</c>) bo'yicha;
/// oylar grafigi esa tahlilning O'Z sanasi bo'yicha (<c>analysis_date</c>,
/// bo'lmasa <c>created_at</c>) — arxiv bir kunda yuklangan bo'lsa ham
/// klinikaning haqiqiy tarixi ko'rinadi.
/// </summary>
public class DashboardOverviewService
{
    public const int Months = 12;
    private const int ListLimit = 8;

    private static readonly string[] Types = { "ecg", "holter", "smad", "lab" };

    // tur → (jadval, biriktirilgan shifokorlar jadvali, undagi tashqi kalit)
    private static readonly Dictionary<string, (string Table, string LinkTable, string LinkColumn)> Tables = new()
    {
        ["ecg"] = ("ecg_analyses", "ecg_analyse_doctors", "ecg_analyse_id"),
        ["holter"] = ("holter_analyses", "holter_analyse_doctors", "holter_analyse_id"),
        ["smad"] = ("smad_analyses", "smad_analyse_doctors", "smad_analyse_id"),
        ["lab"] = ("lab_analyses", "lab_analyse_doctors", "lab_analyse_id"),
    };

    private readonly MedDataDB _db;
    private readonly IConfiguration _config;

    public DashboardOverviewService(MedDataDB db, IConfiguration config)
    {
        _db = db;
        _config = config;
    }

    private string TzName => _config["App:TimeZone"] ?? AppTime.DefaultTimeZoneId;

    private static long L(object? v) => v == null ? 0 : Convert.ToInt64(v);

    /// <summary>Foydalanuvchi qamrovi yo'q bo'lsa (klinikasiz, profilsiz) — <c>null</c>.</summary>
    public async Task<object?> GetAsync(int userId)
    {
        var user = await _db.Users.AsNoTracking().Include(u => u.Doctor)
            .FirstOrDefaultAsync(u => u.Id == userId);
        if (user == null) return null;

        string scope;
        var args = new Dictionary<string, object?>();
        if (user.RoleId == RoleConstants.Doctor && user.Doctor != null)
        {
            scope = "doctor";
            args["@did"] = user.Doctor.Id;
        }
        else if (user.RoleId == RoleConstants.Nurse && user.Doctor != null)
        {
            scope = "nurse";
            args["@did"] = user.Doctor.Id;
        }
        else if ((user.RoleId == RoleConstants.Admin || user.RoleId == RoleConstants.Director) && user.ClinicId != null)
        {
            scope = "clinic";
            args["@cid"] = user.ClinicId.Value;
        }
        else
        {
            return null;
        }

        var (todayUtc, _) = AppTime.LocalDayBoundsUtc(_config);
        var localNow = AppTime.LocalNow(_config);
        var monthStartLocal = new DateTime(localNow.Year, localNow.Month, 1);
        var (monthUtc, _) = AppTime.LocalDayBoundsUtc(_config, monthStartLocal);
        var seriesStartLocal = monthStartLocal.AddMonths(-(Months - 1));
        var (seriesUtc, _) = AppTime.LocalDayBoundsUtc(_config, seriesStartLocal);
        args["@today"] = todayUtc;
        args["@month"] = monthUtc;
        args["@series"] = seriesUtc;

        var a = AnalysesSql(scope);

        // ── Tur bo'yicha: jami / bugun / shu oy / holat / jiddiylik ─────
        var byTypeRows = await SqlRows.QueryAsync(_db, $@"
            WITH a AS ({a})
            SELECT t,
                   count(*)                                          AS total,
                   count(*) FILTER (WHERE created_at >= @today)      AS today,
                   count(*) FILTER (WHERE created_at >= @month)      AS month,
                   count(*) FILTER (WHERE status = 2)                AS ready,
                   count(*) FILTER (WHERE status IN (0, 1))          AS pending,
                   count(*) FILTER (WHERE status = -1)               AS failed,
                   count(*) FILTER (WHERE status = 3)                AS mismatch,
                   count(*) FILTER (WHERE status = 2 AND sev = '1')  AS normal,
                   count(*) FILTER (WHERE status = 2 AND sev = '2')  AS moderate,
                   count(*) FILTER (WHERE status = 2 AND sev = '3')  AS severe
              FROM a
             GROUP BY t", args);

        var types = Types.Select(t =>
        {
            var r = byTypeRows.FirstOrDefault(x => (string?)x["t"] == t);
            long ready = L(r?["ready"]), normal = L(r?["normal"]), moderate = L(r?["moderate"]), severe = L(r?["severe"]);
            return new TypeStats(t, L(r?["total"]), L(r?["today"]), L(r?["month"]), ready, L(r?["pending"]),
                L(r?["failed"]), L(r?["mismatch"]), normal, moderate, severe, ready - normal - moderate - severe);
        }).ToList();

        // ── Bemorlar: bemorlar ro'yxati bilan AYNAN bir xil qoida ───────
        var visibleIds = PatientVisibility.VisiblePatientIds(_db, user);
        var patients = await _db.Patcients.AsNoTracking().CountAsync(p => visibleIds.Contains(p.Id));

        // ── Oylar bo'yicha (tahlil sanasi), oxirgi 12 oy ────────────────
        var monthly = await SqlRows.QueryAsync(_db, $@"
            WITH a AS ({a})
            SELECT to_char(date_trunc('month', adate AT TIME ZONE '{TzName}'), 'YYYY-MM') AS m, t, count(*) AS n
              FROM a
             WHERE adate >= @series
             GROUP BY 1, 2", args);

        var series = Enumerable.Range(0, Months).Select(i =>
        {
            var key = seriesStartLocal.AddMonths(i).ToString("yyyy-MM");
            var counts = Types.ToDictionary(t => t,
                t => L(monthly.FirstOrDefault(r => (string?)r["m"] == key && (string?)r["t"] == t)?["n"]));
            return new { month = key, counts, total = counts.Values.Sum() };
        }).ToList();

        // ── Oxirgi yuklangan va e'tibor talab qiladigan (xavfli) tahlillar ─
        const string listColumns = @"
                   a.t, a.id, a.status, a.sev, a.created_at, a.adate, a.document_number,
                   concat_ws(' ', p.lastname, p.firstname) AS patient";
        var recentRows = await SqlRows.QueryAsync(_db, $@"
            WITH a AS ({a})
            SELECT {listColumns}
              FROM a LEFT JOIN patients p ON p.id = a.patient_id
             ORDER BY a.created_at DESC NULLS LAST, a.id DESC
             LIMIT {ListLimit}", args);
        var severeRows = await SqlRows.QueryAsync(_db, $@"
            WITH a AS ({a})
            SELECT {listColumns}
              FROM a LEFT JOIN patients p ON p.id = a.patient_id
             WHERE a.status = 2 AND a.sev = '3'
             ORDER BY a.adate DESC NULLS LAST, a.id DESC
             LIMIT {ListLimit}", args);

        // ── Faqat admin/direktor: xodimlar tarkibi va faolligi ──────────
        object? staff = null;
        if (scope == "clinic")
        {
            var byRole = await _db.Users.AsNoTracking()
                .Where(u => u.ClinicId == user.ClinicId)
                .GroupBy(u => u.RoleId)
                .Select(g => new { roleId = g.Key, count = g.Count() })
                .ToListAsync();

            var top = await SqlRows.QueryAsync(_db, $@"
                WITH a AS ({a})
                SELECT d.id, concat_ws(' ', d.lastname, d.firstname) AS name, u.role_id,
                       count(*)                                     AS total,
                       count(*) FILTER (WHERE a.created_at >= @month) AS month,
                       count(*) FILTER (WHERE a.created_at >= @today) AS today,
                       max(a.created_at)                            AS last_at
                  FROM a
                  JOIN doctors d ON d.id = a.created_doctor_id
                  LEFT JOIN users u ON u.id = d.user_id
                 GROUP BY d.id, d.lastname, d.firstname, u.role_id
                 ORDER BY total DESC, d.id
                 LIMIT {ListLimit}", args);

            staff = new
            {
                total = byRole.Sum(x => x.count),
                doctors = byRole.Where(x => x.roleId == RoleConstants.Doctor).Sum(x => x.count),
                nurses = byRole.Where(x => x.roleId == RoleConstants.Nurse).Sum(x => x.count),
                top = top.Select(r => new
                {
                    id = Convert.ToInt32(r["id"]),
                    name = (string?)r["name"],
                    roleId = r["role_id"] == null ? (int?)null : Convert.ToInt32(r["role_id"]),
                    total = L(r["total"]),
                    month = L(r["month"]),
                    today = L(r["today"]),
                    lastAt = r["last_at"],
                }),
            };
        }

        // ── Faqat shifokor: o'ziga biriktirilgan, xulosasi yozilmaganlar ─
        object? conclusions = null;
        if (scope == "doctor")
        {
            var rows = await SqlRows.QueryAsync(_db, $@"
                WITH s AS ({AssignedSql()})
                SELECT count(*) AS assigned,
                       count(*) FILTER (WHERE NOT EXISTS (
                           SELECT 1 FROM analysis_diagnoses g
                            WHERE g.analysis_type = s.t AND g.analysis_id = s.id AND g.doctor_id = @did)) AS pending,
                       count(*) FILTER (WHERE NOT s.is_viewed) AS unviewed
                  FROM s", args);
            var r = rows.FirstOrDefault();
            conclusions = new
            {
                assigned = L(r?["assigned"]),
                pending = L(r?["pending"]),
                unviewed = L(r?["unviewed"]),
            };
        }

        // ── Kompleks AI xulosalar ────────────────────────────────────────
        // «Kompleks AI» ro'yxati bilan bir xil qamrov: admin/direktor —
        // klinikaniki; shifokor/hamshira — o'z tahlillari bemorlariniki.
        var combinedWhere = scope == "clinic"
            ? "c.clinic_id = @cid"
            : $"c.patient_id IN (SELECT patient_id FROM ({a}) v)";
        var combinedRow = (await SqlRows.QueryAsync(_db, $@"
            SELECT count(*)                                              AS total,
                   count(*) FILTER (WHERE c.created_at >= @today)        AS today,
                   count(*) FILTER (WHERE c.created_at >= @month)        AS month,
                   count(*) FILTER (WHERE c.status = 2)                  AS ready,
                   count(*) FILTER (WHERE c.status IN (0, 1))            AS pending,
                   count(*) FILTER (WHERE c.status = -1)                 AS failed,
                   count(*) FILTER (WHERE c.is_auto)                     AS auto,
                   count(DISTINCT c.patient_id)                          AS patients,
                   count(*) FILTER (WHERE c.status = 2 AND c.ai_answer_data ->> 'automatic_analysis_bool' = '1') AS normal,
                   count(*) FILTER (WHERE c.status = 2 AND c.ai_answer_data ->> 'automatic_analysis_bool' = '2') AS moderate,
                   count(*) FILTER (WHERE c.status = 2 AND c.ai_answer_data ->> 'automatic_analysis_bool' = '3') AS severe
              FROM combined_analyses c
             WHERE {combinedWhere}", args)).FirstOrDefault();
        long ready = L(combinedRow?["ready"]), cNormal = L(combinedRow?["normal"]),
             cModerate = L(combinedRow?["moderate"]), cSevere = L(combinedRow?["severe"]);
        var combined = new
        {
            total = L(combinedRow?["total"]),
            today = L(combinedRow?["today"]),
            month = L(combinedRow?["month"]),
            ready,
            pending = L(combinedRow?["pending"]),
            failed = L(combinedRow?["failed"]),
            auto = L(combinedRow?["auto"]),
            patients = L(combinedRow?["patients"]),
            normal = cNormal,
            moderate = cModerate,
            severe = cSevere,
            unrated = ready - cNormal - cModerate - cSevere,
        };

        // ── Vipiskalar («Vipiskalar» sahifasi bilan bir xil qamrov) ──────
        // Admin/direktor — klinikaniki; shifokor — o'zi chiqarganlari va o'z
        // bemorlariniki (DischargeSummaryService.VisibleQuery); hamshira — yo'q.
        object? discharges = null;
        if (scope != "nurse")
        {
            var dArgs = new Dictionary<string, object?>(args);
            string dWhere;
            if (scope == "clinic")
            {
                dWhere = "d.clinic_id = @cid";
            }
            else
            {
                dArgs["@dcid"] = user.ClinicId ?? 0;
                dWhere = $"(d.doctor_id = @did OR (d.clinic_id = @dcid AND d.patient_id IN (SELECT patient_id FROM ({a}) v)))";
            }
            var mineSql = scope == "doctor" ? "count(*) FILTER (WHERE d.doctor_id = @did)" : "0";
            var row = (await SqlRows.QueryAsync(_db, $@"
                SELECT count(*)                                         AS total,
                       count(*) FILTER (WHERE d.created_at >= @month)   AS month,
                       count(DISTINCT d.patient_id)                     AS patients,
                       count(DISTINCT d.doctor_id)                      AS doctors,
                       {mineSql}                                        AS mine,
                       round(avg(d.discharge_date - d.admission_date + 1), 1) AS avg_stay
                  FROM discharge_summaries d
                 WHERE {dWhere}", dArgs)).FirstOrDefault();
            discharges = new
            {
                total = L(row?["total"]),
                month = L(row?["month"]),
                patients = L(row?["patients"]),
                doctors = L(row?["doctors"]),
                mine = L(row?["mine"]),
                avgStay = row?["avg_stay"] == null ? (decimal?)null : Convert.ToDecimal(row["avg_stay"]),
            };
        }

        return new
        {
            scope,
            combined,
            discharges,
            months = Months,
            total = Sum(types),
            byType = types,
            patients,
            series,
            recent = recentRows.Select(ListItem),
            attention = severeRows.Select(ListItem),
            staff,
            conclusions,
        };
    }

    private sealed record TypeStats(string type, long total, long today, long month, long ready, long pending,
        long failed, long mismatch, long normal, long moderate, long severe, long unrated);

    private static object Sum(List<TypeStats> x) => new
    {
        total = x.Sum(v => v.total),
        today = x.Sum(v => v.today),
        month = x.Sum(v => v.month),
        ready = x.Sum(v => v.ready),
        pending = x.Sum(v => v.pending),
        failed = x.Sum(v => v.failed),
        mismatch = x.Sum(v => v.mismatch),
        normal = x.Sum(v => v.normal),
        moderate = x.Sum(v => v.moderate),
        severe = x.Sum(v => v.severe),
        unrated = x.Sum(v => v.unrated),
    };

    private static object ListItem(Dictionary<string, object?> r) => new
    {
        type = (string?)r["t"],
        id = Convert.ToInt32(r["id"]),
        status = r["status"] == null ? (int?)null : Convert.ToInt32(r["status"]),
        severity = int.TryParse(r["sev"] as string, out var s) && s is >= 1 and <= 3 ? s : (int?)null,
        createdAt = r["created_at"],
        analysisDate = r["adate"],
        documentNumber = (string?)r["document_number"],
        patient = (string?)r["patient"],
    };

    /// <summary>
    /// To'rt tahlil turi bitta shaklda, qamrov bilan (o'chirilganlarsiz).
    /// Qiymatlar FAQAT parametr orqali (<c>@cid</c>, <c>@did</c>) — matnga
    /// foydalanuvchi ma'lumoti qo'shilmaydi.
    /// </summary>
    private static string AnalysesSql(string scope) => string.Join("\n            UNION ALL\n", Types.Select(t =>
    {
        var (table, link, column) = Tables[t];
        var where = scope switch
        {
            "clinic" => "x.clinic_id = @cid",
            "nurse" => "x.created_doctor_id = @did",
            _ => $"(x.created_doctor_id = @did OR EXISTS (SELECT 1 FROM {link} l WHERE l.{column} = x.id AND l.doctor_id = @did))",
        };
        return $@"
            SELECT '{t}' AS t, x.id, x.patient_id, x.created_doctor_id, x.status, x.ai_severity AS sev,
                   x.document_number, x.created_at, COALESCE(x.analysis_date, x.created_at) AS adate
              FROM {table} x
             WHERE x.deleted_at IS NULL AND {where}";
    }));

    /// <summary>Shifokorga BIRIKTIRILGAN tahlillar (xulosa yozish navbati).</summary>
    private static string AssignedSql() => string.Join("\n            UNION ALL\n", Types.Select(t =>
    {
        var (table, link, column) = Tables[t];
        return $@"
            SELECT '{t}' AS t, x.id, l.is_viewed
              FROM {link} l JOIN {table} x ON x.id = l.{column}
             WHERE l.doctor_id = @did AND x.deleted_at IS NULL";
    }));
}
