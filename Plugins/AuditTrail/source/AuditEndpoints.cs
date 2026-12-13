using Microsoft.AspNetCore.Http;
using SharpPress.Models;
using SharpPress.Plugins;

namespace AuditTrail
{
    public sealed class AuditEndpoints
    {
        public const string ExportAddress = "/admin/audit/export.csv";

        private readonly IPluginContext _context;
        private readonly IPluginDatabase _db;

        public AuditEndpoints(IPluginContext context, IPluginDatabase db)
        {
            _context = context;
            _db = db;
        }

        public void Map()
        {
            _context.MapRoute("GET", ExportAddress, ExportAsync, new PluginRouteOptions { RequiredRole = UserRole.Admin });
        }

        private async Task ExportAsync(HttpContext http)
        {
            var action = http.Request.Query["action"].ToString();
            var text = http.Request.Query["q"].ToString();
            var rows = AuditRules.Filter(await _db.GetAllAsync<AuditEntry>(), action, text);
            http.Response.Headers.ContentDisposition = "attachment; filename=\"audit-log.csv\"";
            http.Response.ContentType = "text/csv; charset=utf-8";
            await http.Response.WriteAsync(AuditRules.Csv(rows));
        }
    }
}
