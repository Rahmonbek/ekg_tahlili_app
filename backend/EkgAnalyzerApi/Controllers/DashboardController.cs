using EkgAnalyzerApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

[ApiController]
[Route("api/dashboard")]
[Authorize]
public class DashboardController : ControllerBase
{
    private readonly DashboardService _service;
    private readonly DashboardOverviewService _overview;

    public DashboardController(DashboardService service, DashboardOverviewService overview)
    {
        _service = service;
        _overview = overview;
    }

    /// <summary>
    /// Bosh sahifa uchun to'liq statistika (admin/direktor — klinika,
    /// shifokor — o'ziniki va biriktirilgani, hamshira — o'zi yuklagani).
    /// GET api/dashboard/overview
    /// </summary>
    [HttpGet("overview")]
    public async Task<IActionResult> GetOverview()
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null || !int.TryParse(userIdClaim.Value, out var userId))
            return Unauthorized(new { message = "Token invalid" });

        var result = await _overview.GetAsync(userId);
        if (result == null)
            return StatusCode(403, new { message = "Statistika uchun klinika yoki xodim profili aniqlanmadi" });
        return Ok(result);
    }

    [HttpGet("statistics")]
    public async Task<IActionResult> GetStatistics()
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null || !int.TryParse(userIdClaim.Value, out var userId))
            return Unauthorized(new { message = "Token invalid" });

        var roleIdClaim = User.Claims.FirstOrDefault(c => c.Type == "roleId");
        if (roleIdClaim == null || !int.TryParse(roleIdClaim.Value, out var roleId))
            return Unauthorized(new { message = "Role claim missing" });

        var result = await _service.GetStatisticsAsync(userId, roleId);
        return Ok(result);
    }

    [HttpGet("unviewed-counts")]
    public async Task<IActionResult> GetUnviewedCounts()
    {
        var userIdClaim = User.Claims.FirstOrDefault(c => c.Type == ClaimTypes.NameIdentifier);
        if (userIdClaim == null || !int.TryParse(userIdClaim.Value, out var userId))
            return Unauthorized(new { message = "Token invalid" });

        var result = await _service.GetUnviewedCountsAsync(userId);
        return Ok(result);
    }
}
