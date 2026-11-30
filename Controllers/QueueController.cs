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

    /// <summary>
    /// Returns baseline empirical metrics from the 300-vehicle petrol pump dataset
    /// </summary>
    [HttpGet("petrol-data")]
    [ProducesResponseType(typeof(PetrolDataPreset), StatusCodes.Status200OK)]
    public IActionResult GetPetrolData()
    {
        return Ok(_engine.GetPresetData());
    }

    /// <summary>
    /// Deterministic priority verification test:
    /// C1 (Arr: 0, Svc: 10, Normal P2), C2 (Arr: 1, Svc: 2, Low P3), C3 (Arr: 2, Svc: 2, High P1)
    /// In FCFS: C1 -> C2 -> C3
    /// In Priority: C1 -> C3 -> C2
    /// </summary>
    [HttpGet("test-priority")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    public IActionResult TestPriority([FromQuery] string mode = "Priority")
    {
        var manual = new List<ManualCustomerInput>
        {
            new() { Id = 1, ArrivalTime = 0, ServiceTime = 10, Priority = 2 },
            new() { Id = 2, ArrivalTime = 1, ServiceTime = 2, Priority = 3 },
            new() { Id = 3, ArrivalTime = 2, ServiceTime = 2, Priority = 1 }
        };

        var req = new SimulationRequest
        {
            Model = "MM1",
            Servers = 1,
            CustomerCount = 3,
            TimeUnit = "seconds",
            PriorityMode = mode,
            ManualCustomers = manual
        };

        var result = _engine.Simulate(req);
        return Ok(result);
    }
}
