using Microsoft.AspNetCore.Mvc;
using PetrolQueueCalculator.Models;
using PetrolQueueCalculator.Services;

namespace PetrolQueueCalculator.Controllers;

[ApiController]
[Route("api")]
public class QueueController : ControllerBase
{
    private readonly QueueEngine _engine;

    public QueueController(QueueEngine engine)
    {
        _engine = engine;
    }

    /// <summary>
    /// Executes analytical queue calculation across all 6 models (M/M/1, M/M/c, M/G/1, M/G/c, G/G/1, G/G/c)
    /// </summary>
    [HttpPost("calculate")]
    [ProducesResponseType(typeof(QueueCalcResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    public IActionResult Calculate([FromBody] QueueCalcRequest request)
    {
        try
        {
            var response = _engine.Calculate(request);
            return Ok(response);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(new ErrorResponse { Error = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse { Error = $"An error occurred: {ex.Message}" });
        }
    }

    /// <summary>
    /// Executes unified discrete-event simulation across all 6 models with c >= 1 and FCFS/Priority disciplines
    /// </summary>
    [HttpPost("simulate")]
    [ProducesResponseType(typeof(SimulationResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    public IActionResult Simulate([FromBody] SimulationRequest request)
    {
        try
        {
            var response = _engine.Simulate(request);
            return Ok(response);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return BadRequest(new ErrorResponse { Error = ex.Message });
        }
        catch (Exception ex)
        {
            return BadRequest(new ErrorResponse { Error = $"An error occurred: {ex.Message}" });
        }
    }
}
