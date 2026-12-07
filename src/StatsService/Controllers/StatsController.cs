using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using StatsService.Domain;

namespace StatsService.Controllers;

[ApiController]
[Route("api/stats")]
public sealed class StatsController(IStatsStore store) : ControllerBase
{
    [HttpGet("leaderboard")]
    [EndpointSummary("Top-spillere (offentlig)")]
    [ProducesResponseType<IReadOnlyList<PlayerStatsView>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Leaderboard([FromQuery] int top = 10) => Ok(await store.LeaderboardAsync(top, HttpContext.RequestAborted));

    [Authorize]
    [HttpGet("players/{username}")]
    [EndpointSummary("Statistik for én spiller")]
    [ProducesResponseType<PlayerStatsView>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Player(string username) =>
        await store.GetAsync(username, HttpContext.RequestAborted) is { } stats ? Ok(stats) : NotFound();
}
