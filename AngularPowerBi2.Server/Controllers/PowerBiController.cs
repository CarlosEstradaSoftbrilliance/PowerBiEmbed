using AngularPowerBi2.Server.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace AngularPowerBi2.Server.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PowerBiController : ControllerBase
    {
        private readonly IPowerBiService _powerBiService;

        public PowerBiController(IPowerBiService powerBiService) => _powerBiService = powerBiService;

        [HttpGet("embed-info")]
        public async Task<IActionResult> GetEmbedInfo()
        {
            try
            {
                var info = await _powerBiService.GetEmbedInfoAsync();
                return Ok(info);
            }
            catch (Exception ex)
            {
                // En producción: loggear con logger estructurado y devolver mensaje controlado
                return StatusCode(500, new { error = "Failed to get embed info", detail = ex.Message });
            }
        }

       
       
    }
}
