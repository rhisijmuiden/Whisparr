using System;
using System.Collections.Generic;
using Microsoft.AspNetCore.Mvc;
using NzbDrone.Core.HealthCheck.Dashboard;
using Whisparr.Api.V3.Health;
using Whisparr.Http;

namespace Whisparr.Api.V3.System
{
    [V3ApiController("system/healthdashboard")]
    public class HealthDashboardController : Controller
    {
        private readonly IHealthDashboardService _dashboardService;

        public HealthDashboardController(IHealthDashboardService dashboardService)
        {
            _dashboardService = dashboardService;
        }

        [HttpGet]
        [Produces("application/json")]
        public HealthDashboardResource Get()
        {
            var dashboard = _dashboardService.Get();

            return new HealthDashboardResource
            {
                GeneratedAt = dashboard.GeneratedAt,
                Overall = dashboard.Overall,
                Folders = dashboard.Folders,
                Disks = dashboard.Disks,
                Indexers = dashboard.Indexers,
                DownloadClients = dashboard.DownloadClients,
                Checks = dashboard.Checks.ToResource(),
                AutoImport = dashboard.AutoImport
            };
        }
    }

    public class HealthDashboardResource
    {
        public DateTime GeneratedAt { get; set; }
        public DashboardState Overall { get; set; }
        public List<FolderHealth> Folders { get; set; }
        public List<DiskHealth> Disks { get; set; }
        public List<ProviderHealth> Indexers { get; set; }
        public List<ProviderHealth> DownloadClients { get; set; }
        public List<HealthResource> Checks { get; set; }
        public AutoImportHealth AutoImport { get; set; }
    }
}
