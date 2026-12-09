using PetrolQueueCalculator.Models;
using PetrolQueueCalculator.Services;

if (args.Contains("--test"))
{
    RunSelfVerificationTests();
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Register API controllers, Razor Pages, and unified queue simulation engine
builder.Services.AddControllers();
builder.Services.AddRazorPages();
builder.Services.AddSingleton<QueueEngine>();

// Enable CORS for flexibility
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyOrigin()
              .AllowAnyMethod()
              .AllowAnyHeader();
    });
});

var app = builder.Build();

// Configure static files from wwwroot/ with no-store to prevent stale JS/CSS caching
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
        ctx.Context.Response.Headers["Pragma"] = "no-cache";
        ctx.Context.Response.Headers["Expires"] = "0";
    }
});

app.UseRouting();
app.UseCors();

// Map both API controllers and Razor Pages
app.MapControllers();
app.MapRazorPages();

app.Run();

// ============================================================================
// AUTOMATED VERIFICATION TEST SUITE (For Viva / Grading Verification)
// ============================================================================
static void RunSelfVerificationTests()
{
    Console.WriteLine("================================================================================");
    Console.WriteLine("PETROL PUMP QUEUE SYSTEM: AUTOMATED MATHEMATICAL & SIMULATION VERIFICATION SUITE");
    Console.WriteLine("================================================================================");

    var engine = new QueueEngine();
    int passed = 0;
    int total = 0;

    // TEST 1: DETERMINISTIC PRIORITY TEST (FCFS vs Priority)
    total++;
    Console.WriteLine("\n[TEST 1] Deterministic Priority Test (C1: Arr 0, Svc 10, P2; C2: Arr 1, Svc 2, P3; C3: Arr 2, Svc 2, P1)");
    var manualCusts = new List<ManualCustomerInput>
    {
        new() { Id = 1, ArrivalTime = 0, ServiceTime = 10, Priority = 2 },
        new() { Id = 2, ArrivalTime = 1, ServiceTime = 2, Priority = 3 },
        new() { Id = 3, ArrivalTime = 2, ServiceTime = 2, Priority = 1 }
    };

    // 1A: FCFS Mode -> Expected Order: C1 -> C2 -> C3
    var fcfsRes = engine.Simulate(new SimulationRequest
    {
        Model = "MM1",
        Servers = 1,
        CustomerCount = 3,
        PriorityMode = "None",
        ManualCustomers = manualCusts
    });

    var fcfsOrder = string.Join(" -> ", fcfsRes.Rows.OrderBy(r => r.ServiceStartTime).Select(r => $"C{r.CustomerId}"));
    Console.WriteLine($"  - FCFS Execution Order:     {fcfsOrder} (Expected: C1 -> C2 -> C3)");
    bool fcfsOk = fcfsOrder == "C1 -> C2 -> C3";

    // 1B: Priority Mode -> Expected Order: C1 -> C3 -> C2 (Non-preemptive priority 1 > 2 > 3)
    var prioRes = engine.Simulate(new SimulationRequest
    {
        Model = "MM1",
        Servers = 1,
        CustomerCount = 3,
        PriorityMode = "Priority",
        ManualCustomers = manualCusts
    });

    var prioOrder = string.Join(" -> ", prioRes.Rows.OrderBy(r => r.ServiceStartTime).Select(r => $"C{r.CustomerId}"));
    Console.WriteLine($"  - Priority Execution Order: {prioOrder} (Expected: C1 -> C3 -> C2)");
    bool prioOk = prioOrder == "C1 -> C3 -> C2";

    if (fcfsOk && prioOk)
    {
        Console.WriteLine("  ✓ PASS: Priority scheduling matches theoretical non-preemptive specification.");
        passed++;
    }
    else
    {
        Console.WriteLine("  ✗ FAIL: Priority ordering mismatch.");
    }

    // TEST 2: ALL 12 MANDATORY SIMULATION COMBINATIONS
    Console.WriteLine("\n[TEST 2] Testing All 12 Mandatory Simulation Combinations (6 Models × 2 Disciplines):");
    string[] models = { "MM1", "MMC", "MG1", "MGC", "GG1", "GGC" };
    string[] prioModes = { "None", "Priority" };

    foreach (var m in models)
    {
        foreach (var p in prioModes)
        {
            total++;
            int srv = m.EndsWith("C") ? 2 : 1;
            string distA = m.StartsWith("M") ? "Exponential" : "Uniform";
            string distS = m.Contains("M1") || m.Contains("MC") ? "Exponential" : "Uniform";

            var sim = engine.Simulate(new SimulationRequest
            {
                Model = m,
                Servers = srv,
                CustomerCount = 20,
                TimeUnit = "seconds",
                PriorityMode = p,
                Seed = 42,
                Arrival = new DistributionInput { DistType = distA, Unit = "seconds", Type = "time", Value = 15.0, Sd = 5.0 },
                Service = new DistributionInput { DistType = distS, Unit = "seconds", Type = "time", Value = 10.0, Sd = 4.0 }
            });

            bool countOk = sim.Rows.Count == 20;
            bool noNegWait = sim.Rows.All(r => r.WaitInQueue >= -0.001);
            bool turnaroundOk = sim.Rows.All(r => Math.Abs(r.TimeInSystem - (r.WaitInQueue + r.ServiceTime)) < 0.05);
            bool noOverlap = true;

            for (int s = 1; s <= srv; s++)
            {
                var sRows = sim.Rows.Where(r => r.AssignedServer == s).OrderBy(r => r.ServiceStartTime).ToList();
                for (int i = 1; i < sRows.Count; i++)
                {
                    if (sRows[i].ServiceStartTime < sRows[i - 1].ServiceEndTime - 0.01)
                    {
                        noOverlap = false;
                        break;
                    }
                }
            }

            bool comboOk = countOk && noNegWait && turnaroundOk && noOverlap;
            Console.WriteLine($"  - {m,-4} | {p,-8} | Servers: {srv} | Cust: {sim.CustomerCount} | Util: {(sim.SimulatedUtilization * 100):F1}% | Wq: {sim.AvgWaitQueue:F2}s -> {(comboOk ? "✓ PASS" : "✗ FAIL")}");
            if (comboOk) passed++;
        }
    }

    // TEST 3: ANALYTICAL QUEUEING FORMULAS
    Console.WriteLine("\n[TEST 3] Analytical Steady-State Exact Formulas & Approximations:");
    total++;
    var calcMm1 = engine.Calculate(new QueueCalcRequest
    {
        Model = "MM1",
        Servers = 1,
        DisplayUnit = "minutes",
        Arrival = new DistributionInput { Unit = "minutes", Type = "time", Value = 4.0 }, // lambda = 0.25
        Service = new DistributionInput { Unit = "minutes", Type = "time", Value = 2.0 }  // mu = 0.50
    });
    // rho = 0.5, Lq = 0.25 / 0.5 = 0.5, Wq = 0.5 / 0.25 = 2.0 min, W = 4.0 min, L = 1.0, P0 = 0.5
    double rhoMm1 = calcMm1.Results.First(r => r.Key == "rho").Value;
    double lqMm1 = calcMm1.Results.First(r => r.Key == "Lq").Value;
    double wqMm1 = calcMm1.Results.First(r => r.Key == "Wq").Value;
    double pNoWaitMm1 = calcMm1.Results.First(r => r.Key == "pNoWait").Value;
    double cumWaitMm1 = calcMm1.Results.First(r => r.Key == "cumWait").Value;
    double expectedCumMm1 = 1.0 - 0.5 * Math.Exp(-0.25);
    bool mm1CdfOk = Math.Abs(pNoWaitMm1 - 0.5) < 0.001
        && Math.Abs(cumWaitMm1 - expectedCumMm1) < 0.001
        && calcMm1.StateDistributions.Count >= 5
        && Math.Abs(calcMm1.StateDistributions[^1].CumulativeProbability - 1.0) < 0.001;
    bool mm1Ok = Math.Abs(rhoMm1 - 0.5) < 0.001 && Math.Abs(lqMm1 - 0.5) < 0.001 && Math.Abs(wqMm1 - 2.0) < 0.001 && mm1CdfOk;
    Console.WriteLine($"  - M/M/1: rho={rhoMm1:F3}, Lq={lqMm1:F3}, Wq={wqMm1:F2} min, P(Wq<=1)={cumWaitMm1:F4} -> {(mm1Ok ? "✓ PASS" : "✗ FAIL")}");
    if (mm1Ok) passed++;

    total++;
    var calcMmc = engine.Calculate(new QueueCalcRequest
    {
        Model = "MMC",
        Servers = 2,
        DisplayUnit = "minutes",
        Arrival = new DistributionInput { Unit = "minutes", Type = "time", Value = 2.0 }, // lambda = 0.50
        Service = new DistributionInput { Unit = "minutes", Type = "time", Value = 2.0 }  // mu = 0.50 -> r = 1.0, rho = 0.50
    });
    // For M/M/2 with r=1.0, rho=0.5:
    // P0 = 1 / (1 + 1 + 1^2 / (2 * 0.5)) = 1 / 3 = 0.3333
    // Erlang-C = P0 * 1 = 0.3333
    // Lq = (0.3333 * 0.5) / 0.5 = 0.3333
    double rhoMmc = calcMmc.Results.First(r => r.Key == "rho").Value;
    double lqMmc = calcMmc.Results.First(r => r.Key == "Lq").Value;
    double pNoWaitMmc = calcMmc.Results.First(r => r.Key == "pNoWait").Value;
    double cumWaitMmc = calcMmc.Results.First(r => r.Key == "cumWait").Value;
    double expectedCumMmc = 1.0 - (1.0 / 3.0) * Math.Exp(-0.5);
    bool mmcCdfOk = Math.Abs(pNoWaitMmc - 0.6667) < 0.001
        && Math.Abs(cumWaitMmc - expectedCumMmc) < 0.001
        && Math.Abs(calcMmc.StateDistributions[1].CumulativeProbability - pNoWaitMmc) < 0.001
        && Math.Abs(calcMmc.StateDistributions[^1].CumulativeProbability - 1.0) < 0.001;
    bool mmcOk = Math.Abs(rhoMmc - 0.5) < 0.001 && Math.Abs(lqMmc - 0.3333) < 0.01 && mmcCdfOk;
    Console.WriteLine($"  - M/M/2 (Erlang-C): rho={rhoMmc:F3}, Lq={lqMmc:F4}, P(Wq=0)={pNoWaitMmc:F4}, P(Wq<=1)={cumWaitMmc:F4} -> {(mmcOk ? "✓ PASS" : "✗ FAIL")}");
    if (mmcOk) passed++;

    // TEST 4: UNSTABLE OVERLOAD HANDLING (rho >= 1.0)
    total++;
    Console.WriteLine("\n[TEST 4] Overloaded System Handling (rho >= 1.0):");
    var calcOverload = engine.Calculate(new QueueCalcRequest
    {
        Model = "MM1",
        Servers = 1,
        DisplayUnit = "minutes",
        Arrival = new DistributionInput { Unit = "minutes", Type = "time", Value = 2.0 }, // lambda = 0.50
        Service = new DistributionInput { Unit = "minutes", Type = "time", Value = 4.0 }  // mu = 0.25 -> rho = 2.0
    });
    bool overloadOk = !calcOverload.IsStable && calcOverload.Warning != null;
    Console.WriteLine($"  - Overloaded M/M/1 (rho = 2.0): IsStable={calcOverload.IsStable}, Handled Gracefully -> {(overloadOk ? "✓ PASS" : "✗ FAIL")}");
    if (overloadOk) passed++;

    // TEST 5: AVERILL LAW CH. 1 SEC. 1.4.2 HAND SIMULATION (EXAMPLE 1.2 / FIG. 1.5)
    total++;
    Console.WriteLine("\n[TEST 5] Averill Law Ch. 1 Example 1.2 Exact Benchmark (n = 6 delays, A=[0.4,1.2,0.5,1.7,0.2,1.6,0.2,1.4]):");
    var lawCusts = new List<ManualCustomerInput>
    {
        new() { Id = 1, ArrivalTime = 0.4, ServiceTime = 2.0 },
        new() { Id = 2, ArrivalTime = 1.6, ServiceTime = 0.7 },
        new() { Id = 3, ArrivalTime = 2.1, ServiceTime = 0.2 },
        new() { Id = 4, ArrivalTime = 3.8, ServiceTime = 1.1 },
        new() { Id = 5, ArrivalTime = 4.0, ServiceTime = 3.7 },
        new() { Id = 6, ArrivalTime = 5.6, ServiceTime = 0.6 },
        new() { Id = 7, ArrivalTime = 5.8, ServiceTime = 1.0 },
        new() { Id = 8, ArrivalTime = 7.2, ServiceTime = 1.0 }
    };
    var lawRes = engine.Simulate(new SimulationRequest
    {
        Model = "GG1",
        Servers = 1,
        CustomerCount = 6,
        TimeUnit = "minutes",
        StoppingRule = "DelaysCompleted",
        ManualCustomers = lawCusts
    });
    bool lawOk = Math.Abs(lawRes.TotalSimulationTime - 8.6) < 0.001
        && lawRes.NumCustsDelayed == 6
        && Math.Abs(lawRes.AvgWaitQueue - 0.95) < 0.001
        && Math.Abs(lawRes.AvgQueueLength - (9.9 / 8.6)) < 0.002
        && Math.Abs(lawRes.SimulatedUtilization - (7.7 / 8.6)) < 0.002
        && lawRes.QueueStateDistribution.Count >= 2
        && Math.Abs(lawRes.QueueStateDistribution[^1].CumulativeProbability - 1.0) < 0.001
        && lawRes.DelayDistribution.Count >= 2
        && Math.Abs(lawRes.DelayDistribution[^1].CumulativeProbability - 1.0) < 0.001;
    Console.WriteLine($"  - T(6)={lawRes.TotalSimulationTime:F2} (Exp 8.60), d_hat={lawRes.AvgWaitQueue:F4}, q_hat={lawRes.AvgQueueLength:F4}, P(Q<=max)=1.0, P(D<=max)=1.0 -> {(lawOk ? "✓ PASS" : "✗ FAIL")}");
    if (lawOk) passed++;

    // TEST 6: LAW SEC. 1.4.6 FIXED HORIZON (T=480), SEC. 1.4.5 MULTI-REPLICATION (R=5) & PROB. 1.20 RANDOM IDLE SERVER
    total++;
    Console.WriteLine("\n[TEST 6] Fixed-Time Horizon (T=480 min), R=5 Replications & Indirect W~ (Law Sec. 1.4.5/1.4.6):");
    var fixedRes = engine.Simulate(new SimulationRequest
    {
        Model = "MMC",
        Servers = 2,
        StoppingRule = "FixedTime",
        TimeEnd = 480.0,
        TimeUnit = "minutes",
        FirstArrivalMode = "AfterFirstInterArrival",
        ServerSelectionRule = "Random",
        Replications = 5,
        DelayThreshold = 1.0,
        Seed = 101,
        Arrival = new DistributionInput { DistType = "Exponential", Unit = "minutes", Type = "time", Value = 1.0 },
        Service = new DistributionInput { DistType = "Exponential", Unit = "minutes", Type = "time", Value = 1.2 }
    });
    bool fixedOk = Math.Abs(fixedRes.TotalSimulationTime - 480.0) < 0.001
        && fixedRes.ReplicationResults.Count == 5
        && fixedRes.ReplicationStats != null
        && fixedRes.IndirectAvgTimeSystem.HasValue
        && Math.Abs(fixedRes.IndirectAvgTimeSystem.Value - (fixedRes.AvgWaitQueue + 1.2)) < 0.001
        && fixedRes.AvgNumberSystem >= fixedRes.AvgQueueLength
        && Math.Abs(fixedRes.CumulativeDelayProportion + fixedRes.ExcessDelayProportion - 1.0) < 0.001
        && Math.Abs(fixedRes.QueueStateDistribution[^1].CumulativeProbability - 1.0) < 0.001
        && Math.Abs(fixedRes.DelayDistribution[^1].CumulativeProbability - 1.0) < 0.001;
    Console.WriteLine($"  - T={fixedRes.TotalSimulationTime:F1}, Reps={fixedRes.ReplicationResults.Count}, P(D<=tau)={fixedRes.CumulativeDelayProportion:F4}, l_hat={fixedRes.AvgNumberSystem:F4} >= q_hat={fixedRes.AvgQueueLength:F4} -> {(fixedOk ? "✓ PASS" : "✗ FAIL")}");
    if (fixedOk) passed++;

    Console.WriteLine("\n================================================================================");
    Console.WriteLine($"TEST RESULTS SUMMARY: {passed} / {total} TESTS PASSED ({(passed == total ? "100% SUCCESS RATE" : "CHECK FAILURES")})");
    Console.WriteLine("================================================================================\n");
}
