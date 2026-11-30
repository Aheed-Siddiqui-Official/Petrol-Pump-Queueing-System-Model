using System.Globalization;
using PetrolQueueCalculator.Models;

namespace PetrolQueueCalculator.Services;

public class QueueEngine
{
    private static readonly Dictionary<string, double> Units = new(StringComparer.OrdinalIgnoreCase)
    {
        ["seconds"] = 1.0,
        ["minutes"] = 60.0,
        ["hours"] = 3600.0
    };

    private static readonly Dictionary<string, string> UnitSingular = new(StringComparer.OrdinalIgnoreCase)
    {
        ["seconds"] = "second",
        ["minutes"] = "minute",
        ["hours"] = "hour"
    };

    private static readonly PetrolDataPreset CachedPreset = new();

    public PetrolDataPreset GetPresetData() => CachedPreset;

    // ------------------------------------------------------------------------
    // 1. Analytical Queueing Calculator
    // Supports: M/M/1, M/M/c, M/G/1, M/G/c, G/G/1, G/G/c (c >= 1)
    // ------------------------------------------------------------------------
    public QueueCalcResponse Calculate(QueueCalcRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rawModel = request.Model?.Trim().ToUpperInvariant() ?? "MM1";
        var c = Math.Max(1, request.Servers);

        // Normalize model string
        string model = rawModel switch
        {
            "MM1" or "MMC" => c > 1 ? "MMC" : "MM1",
            "MG1" or "MGC" => c > 1 ? "MGC" : "MG1",
            "GG1" or "GGC" => c > 1 ? "GGC" : "GG1",
            _ => throw new ArgumentException($"Unknown queue model '{rawModel}'. Supported models: M/M/1, M/M/c, M/G/1, M/G/c, G/G/1, G/G/c.")
        };

        var displayUnit = request.DisplayUnit?.Trim().ToLowerInvariant() ?? "minutes";
        if (!Units.TryGetValue(displayUnit, out _))
        {
            throw new ArgumentException("Unknown display unit. Supported units: seconds, minutes, hours.");
        }

        var arr = ReadSide(request.Arrival, "Arrival", displayUnit, model.StartsWith("GG"));
        var svc = ReadSide(request.Service, "Service", displayUnit, model != "MM1" && model != "MMC");

        var one = UnitSingular[displayUnit];
        var lambda = 1.0 / arr.Mean;
        var mu = 1.0 / svc.Mean;
        var r = lambda / mu; // traffic intensity (offered load)
        var rho = r / c;    // server utilization

        var steps = new List<string>
        {
            $"1. λ = 1 / mean inter-arrival time = 1 / {F(arr.Mean)} = {F(lambda)} per {one}",
            $"2. μ = 1 / mean service time = 1 / {F(svc.Mean)} = {F(mu)} per {one}",
            $"3. c = {c} server{(c > 1 ? "s" : "")}, r = λ / μ = {F(lambda)} / {F(mu)} = {F(r)}",
            $"4. ρ = r / c = {F(r)} / {c} = {F(rho)}"
        };

        if (rho >= 1.0)
        {
            steps.Add($"5. WARNING: System is unstable (ρ = {F(rho)} ≥ 1.0). Queue length and waiting times diverge to infinity in steady state.");
            steps.Add("6. Steady-state metrics cannot be evaluated for overloaded systems. Finite-customer transient simulation is available in Tab 2.");

            return new QueueCalcResponse
            {
                Model = model,
                Servers = c,
                IsStable = false,
                Warning = $"System is unstable: utilization ρ = {F(rho)} ≥ 1.0. Arrival rate exceeds total service capacity ({c} × {F(mu)} = {F(c * mu)}/min).",
                Results = new List<QueueMetricItem>
                {
                    new() { Key = "rho", Label = "Utilization (ρ)", Value = Math.Round(rho, 4), Unit = string.Empty }
                },
                Steps = steps
            };
        }

        double lq, wq, p0;

        switch (model)
        {
            case "MM1":
                p0 = 1.0 - rho;
                lq = Math.Pow(rho, 2) / (1.0 - rho);
                steps.Add($"5. P0 = 1 - ρ = 1 - {F(rho)} = {F(p0)}");
                steps.Add($"6. Lq = ρ² / (1 - ρ) = {F(rho)}² / (1 - {F(rho)}) = {F(lq)}");
                break;

            case "MMC":
                var (p0Mmc, erlangC) = CalculateErlangC(c, r, rho);
                p0 = p0Mmc;
                lq = (erlangC * rho) / (1.0 - rho);
                steps.Add($"5. Erlang-C Probability C(c, r) = {F(erlangC)}, P0 = {F(p0)}");
                steps.Add($"6. Lq = [C(c, r) × ρ] / (1 - ρ) = [{F(erlangC)} × {F(rho)}] / (1 - {F(rho)}) = {F(lq)}");
                break;

            case "MG1": // Pollaczek-Khinchine Formula
                p0 = 1.0 - rho;
                var varS = Math.Pow(svc.Sd, 2);
                lq = (Math.Pow(lambda, 2) * varS + Math.Pow(rho, 2)) / (2.0 * (1.0 - rho));
                steps.Add($"5. σs² (service variance) = {F(svc.Sd)}² = {F(varS)}");
                steps.Add($"6. Lq = (λ²σs² + ρ²) / [2(1 - ρ)] = ({F(lambda)}² × {F(varS)} + {F(rho)}²) / [2(1 - {F(rho)})] = {F(lq)}");
                steps.Add($"7. P0 = 1 - ρ = {F(p0)}");
                break;

            case "MGC": // Lee-Longton Approximation
                var (p0Mgc, erlangCMgc) = CalculateErlangC(c, r, rho);
                p0 = p0Mgc;
                var cs2Mgc = Math.Pow(svc.Sd / svc.Mean, 2);
                var lqMmcMgc = (erlangCMgc * rho) / (1.0 - rho);
                lq = lqMmcMgc * ((1.0 + cs2Mgc) / 2.0);
                steps.Add($"5. Cs² = (σs / mean)² = ({F(svc.Sd)} / {F(svc.Mean)})² = {F(cs2Mgc)}");
                steps.Add($"6. Lq(M/M/c) = {F(lqMmcMgc)} (via Erlang-C C={F(erlangCMgc)})");
                steps.Add($"7. Lq(M/G/c) ≈ Lq(M/M/c) × [(1 + Cs²) / 2] = {F(lqMmcMgc)} × [(1 + {F(cs2Mgc)}) / 2] = {F(lq)}");
                steps.Add($"8. P0 ≈ {F(p0)}");
                break;

            case "GG1": // Kingman / Sakasegawa Single-Server Approximation
                p0 = 1.0 - rho;
                var ca2Gg1 = Math.Pow(arr.Sd / arr.Mean, 2);
                var cs2Gg1 = Math.Pow(svc.Sd / svc.Mean, 2);
                var wqGg1 = (rho / (1.0 - rho)) * ((ca2Gg1 + cs2Gg1) / 2.0) * svc.Mean;
                lq = lambda * wqGg1;
                steps.Add($"5. Ca² = ({F(arr.Sd)} / {F(arr.Mean)})² = {F(ca2Gg1)}, Cs² = ({F(svc.Sd)} / {F(svc.Mean)})² = {F(cs2Gg1)}");
                steps.Add($"6. Wq ≈ [ρ / (1 - ρ)] × [(Ca² + Cs²) / 2] × (1/μ) = [{F(rho)} / (1 - {F(rho)})] × [{F((ca2Gg1 + cs2Gg1) / 2.0)}] × {F(svc.Mean)} = {F(wqGg1)} {displayUnit}");
                steps.Add($"7. Lq = λ × Wq = {F(lambda)} × {F(wqGg1)} = {F(lq)}");
                steps.Add($"8. P0 ≈ 1 - ρ = {F(p0)}");
                break;

            case "GGC": // Sakasegawa Multi-Server Approximation
                var ca2Ggc = Math.Pow(arr.Sd / arr.Mean, 2);
                var cs2Ggc = Math.Pow(svc.Sd / svc.Mean, 2);
                var exponent = Math.Sqrt(2.0 * (c + 1.0));
                lq = (Math.Pow(rho, exponent) / (1.0 - rho)) * ((ca2Ggc + cs2Ggc) / 2.0);
                var (p0Ggc, _) = CalculateErlangC(c, r, rho);
                p0 = p0Ggc;
                steps.Add($"5. Ca² = {F(ca2Ggc)}, Cs² = {F(cs2Ggc)}, Sakasegawa exponent √(2(c+1)) = {F(exponent)}");
                steps.Add($"6. Lq ≈ [ρ^√(2(c+1)) / (1 - ρ)] × [(Ca² + Cs²) / 2] = [{F(Math.Pow(rho, exponent))} / {F(1.0 - rho)}] × {F((ca2Ggc + cs2Ggc) / 2.0)} = {F(lq)}");
                steps.Add($"7. P0 ≈ {F(p0)} (M/M/c approximation)");
                break;

            default:
                throw new ArgumentException("Unknown queue model.");
        }

        wq = lq / lambda;
        var w = wq + (1.0 / mu);
        var l = lambda * w;

        int stepNum = steps.Count + 1;
        steps.Add($"{stepNum++}. Wq = Lq / λ = {F(lq)} / {F(lambda)} = {F(wq)} {displayUnit}");
        steps.Add($"{stepNum++}. W = Wq + 1/μ = {F(wq)} + {F(svc.Mean)} = {F(w)} {displayUnit}");
        steps.Add($"{stepNum++}. L = λ × W = {F(lambda)} × {F(w)} = {F(l)} vehicles");

        var results = new List<QueueMetricItem>
        {
            new() { Key = "rho", Label = "Utilization (ρ)", Value = Math.Round(rho, 4), Unit = string.Empty },
            new() { Key = "Lq", Label = "Mean Number in Queue (Lq)", Value = Math.Round(lq, 4), Unit = string.Empty },
            new() { Key = "Wq", Label = "Mean Wait in Queue (Wq)", Value = Math.Round(wq, 4), Unit = displayUnit },
            new() { Key = "L", Label = "Mean Number in System (L)", Value = Math.Round(l, 4), Unit = string.Empty },
            new() { Key = "W", Label = "Mean Wait in System (W)", Value = Math.Round(w, 4), Unit = displayUnit },
            new() { Key = "p0", Label = "Idle Probability (P0)", Value = Math.Round(p0, 4), Unit = string.Empty }
        };

        return new QueueCalcResponse
        {
            Model = model,
            Servers = c,
            IsStable = true,
            Results = results,
            Steps = steps
        };
    }

    private static (double P0, double ErlangC) CalculateErlangC(int c, double r, double rho)
    {
        double sum = 0.0;
        double term = 1.0;
        for (int k = 0; k < c; k++)
        {
            if (k > 0) term *= r / k;
            sum += term;
        }
        double lastTerm = term * (r / c) / (1.0 - rho);
        double p0 = 1.0 / (sum + lastTerm);
        double erlangC = p0 * lastTerm;
        return (p0, erlangC);
    }

    // ------------------------------------------------------------------------
    // 2. Unified Discrete-Event Simulation Engine
    // Supports: All 6 models, c >= 1 servers, FCFS and Non-Preemptive Priority
    // ------------------------------------------------------------------------
    public SimulationResponse Simulate(SimulationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var timeUnit = request.TimeUnit?.Trim().ToLowerInvariant() ?? "seconds";
        if (!Units.TryGetValue(timeUnit, out _))
        {
            throw new ArgumentException("Unknown time unit. Supported units: seconds, minutes, hours.");
        }

        var servers = Math.Clamp(request.Servers, 1, 10);
        var customerCount = Math.Clamp(request.CustomerCount, 1, 500);
        var isPriorityMode = string.Equals(request.PriorityMode, "Priority", StringComparison.OrdinalIgnoreCase);

        var rng = request.Seed.HasValue ? new Random(request.Seed.Value) : new Random();

        // Customer Pre-Generation
        var customers = new List<CustomerSimRecord>();

        if (request.ManualCustomers != null && request.ManualCustomers.Count > 0)
        {
            customerCount = request.ManualCustomers.Count;
            foreach (var mc in request.ManualCustomers)
            {
                customers.Add(new CustomerSimRecord
                {
                    Id = mc.Id,
                    ArrivalTime = mc.ArrivalTime,
                    InterArrivalTime = mc.ArrivalTime, // adjusted below
                    ServiceTime = Math.Max(0.01, mc.ServiceTime),
                    Priority = Math.Clamp(mc.Priority, 1, 3),
                    RandomArrival = null,
                    RandomService = null
                });
            }
            // Sort by arrival time initially
            customers = customers.OrderBy(c => c.ArrivalTime).ThenBy(c => c.Id).ToList();
            for (int i = 0; i < customers.Count; i++)
            {
                customers[i].InterArrivalTime = i == 0 ? customers[0].ArrivalTime : Math.Round(customers[i].ArrivalTime - customers[i - 1].ArrivalTime, 2);
            }
        }
        else
        {
            var arr = ReadSide(request.Arrival, "Arrival", timeUnit, false);
            var svc = ReadSide(request.Service, "Service", timeUnit, false);

            double clock = 0.0;
            for (int i = 1; i <= customerCount; i++)
            {
                double rArr = Math.Round(rng.NextDouble(), 5);
                if (rArr < 0.00001) rArr = 0.00001;
                if (rArr > 0.99999) rArr = 0.99999;

                double ia = 0.0;
                if (i > 1)
                {
                    ia = GenerateRandomVariate(request.Arrival?.DistType, arr.Mean, arr.Sd, request.Arrival?.ParamA, request.Arrival?.ParamB, rArr, rng);
                    ia = Math.Max(0.01, Math.Round(ia, 2));
                    clock = Math.Round(clock + ia, 2);
                }

                double rSvc = Math.Round(rng.NextDouble(), 5);
                if (rSvc < 0.00001) rSvc = 0.00001;
                if (rSvc > 0.99999) rSvc = 0.99999;

                double st = GenerateRandomVariate(request.Service?.DistType, svc.Mean, svc.Sd, request.Service?.ParamA, request.Service?.ParamB, rSvc, rng);
                st = Math.Max(0.01, Math.Round(st, 2));

                // Priority: 1 (High: 20%), 2 (Normal: 60%), 3 (Low: 20%)
                int prio = 2;
                if (isPriorityMode)
                {
                    double pRoll = rng.NextDouble();
                    prio = pRoll < 0.20 ? 1 : (pRoll < 0.80 ? 2 : 3);
                }

                customers.Add(new CustomerSimRecord
                {
                    Id = i,
                    RandomArrival = i == 1 ? null : rArr,
                    InterArrivalTime = ia,
                    ArrivalTime = clock,
                    RandomService = rSvc,
                    ServiceTime = st,
                    Priority = prio
                });
            }
        }

        // Discrete-Event Simulation Loop
        // Server state
        var serverFreeAt = new double[servers + 1];
        var serverBusyTime = new double[servers + 1];
        var serverServedCount = new int[servers + 1];
        var serverLastCustomerEnd = new double[servers + 1];

        var waitingQueue = new List<CustomerSimRecord>();
        var completedList = new List<SimulationTraceRow>();
        var queueSteps = new List<QueueStepPoint> { new() { Time = 0.0, QueueLength = 0 } };

        int nextArrivalIndex = 0;
        double currentSimClock = 0.0;

        // Run until all customers have been served
        while (completedList.Count < customerCount)
        {
            // Identify earliest completion among busy servers
            double earliestCompletion = double.MaxValue;
            int serverWithEarliestCompletion = -1;
            for (int s = 1; s <= servers; s++)
            {
                if (serverFreeAt[s] > currentSimClock && serverFreeAt[s] < earliestCompletion)
                {
                    earliestCompletion = serverFreeAt[s];
                    serverWithEarliestCompletion = s;
                }
            }

            // Next arrival timestamp
            double nextArrivalClock = nextArrivalIndex < customerCount ? customers[nextArrivalIndex].ArrivalTime : double.MaxValue;

            // Determine if next event is arrival or completion
            if (nextArrivalClock <= earliestCompletion && nextArrivalIndex < customerCount)
            {
                // Advance clock to arrival
                currentSimClock = nextArrivalClock;
                var arrivingCust = customers[nextArrivalIndex++];
                waitingQueue.Add(arrivingCust);

                // Record queue step
                queueSteps.Add(new QueueStepPoint { Time = currentSimClock, QueueLength = waitingQueue.Count });

                // Try to dispatch any available servers
                DispatchWaitingCustomers(currentSimClock, servers, serverFreeAt, serverBusyTime, serverServedCount, serverLastCustomerEnd, waitingQueue, completedList, queueSteps, isPriorityMode);
            }
            else if (earliestCompletion < double.MaxValue)
            {
                // Advance clock to service completion
                currentSimClock = earliestCompletion;

                // Server s is now free; try to dispatch waiting customers
                DispatchWaitingCustomers(currentSimClock, servers, serverFreeAt, serverBusyTime, serverServedCount, serverLastCustomerEnd, waitingQueue, completedList, queueSteps, isPriorityMode);
            }
            else
            {
                // No servers busy and no arrivals left
                break;
            }
        }

        // Sort completed trace by Customer ID for pristine textbook presentation
        var rows = completedList.OrderBy(r => r.CustomerId).ToList();

        double totalSimTime = 0.0;
        for (int s = 1; s <= servers; s++)
        {
            if (serverFreeAt[s] > totalSimTime) totalSimTime = serverFreeAt[s];
        }
        if (totalSimTime <= 0.0) totalSimTime = 1.0;

        // Build server stats
        var serverStats = new List<ServerStat>();
        double totalBusy = 0.0;
        for (int s = 1; s <= servers; s++)
        {
            double busy = Math.Round(serverBusyTime[s], 2);
            double idle = Math.Round(Math.Max(0.0, totalSimTime - busy), 2);
            double util = Math.Round(busy / totalSimTime, 4);
            totalBusy += busy;

            serverStats.Add(new ServerStat
            {
                ServerId = s,
                BusyTime = busy,
                IdleTime = idle,
                Utilization = util,
                CustomersServed = serverServedCount[s]
            });
        }

        double simUtil = Math.Round(totalBusy / (servers * totalSimTime), 4);
        double sumWait = rows.Sum(r => r.WaitInQueue);
        double sumSystem = rows.Sum(r => r.TimeInSystem);
        double avgWq = Math.Round(sumWait / customerCount, 4);
        double avgW = Math.Round(sumSystem / customerCount, 4);
        double avgLq = Math.Round(sumWait / totalSimTime, 4); // Exact time-weighted average queue length
        double avgL = Math.Round(sumSystem / totalSimTime, 4);  // Exact time-weighted average number in system
        double avgSvc = Math.Round(rows.Average(r => r.ServiceTime), 2);
        double avgInterArr = rows.Skip(1).Any() ? Math.Round(rows.Skip(1).Average(r => r.InterArrivalTime), 2) : 0.0;
        double maxWait = Math.Round(rows.Max(r => r.WaitInQueue), 2);
        int maxQueue = queueSteps.Any() ? queueSteps.Max(q => q.QueueLength) : 0;
        double throughput = Math.Round((double)customerCount / totalSimTime, 4);
        int customersWaited = rows.Count(r => r.WaitInQueue > 0.001);
        double customersWaitedPct = Math.Round((double)customersWaited / customerCount * 100.0, 1);

        // Priority Breakdown Stats
        var priorityStats = new List<PriorityStat>();
        if (isPriorityMode)
        {
            for (int p = 1; p <= 3; p++)
            {
                var pRows = rows.Where(r => r.Priority == p).ToList();
                if (pRows.Count > 0)
                {
                    priorityStats.Add(new PriorityStat
                    {
                        Priority = p,
                        PriorityName = GetPriorityName(p),
                        Count = pRows.Count,
                        AvgWaitQueue = Math.Round(pRows.Average(r => r.WaitInQueue), 4),
                        AvgTimeSystem = Math.Round(pRows.Average(r => r.TimeInSystem), 4)
                    });
                }
            }
        }

        // Theoretical Comparison (if arrival and service rates available)
        double? theoRho = null, theoLq = null, theoWq = null, theoL = null, theoW = null, theoP0 = null;
        bool isStable = true;
        if (request.Arrival?.Value > 0 && request.Service?.Value > 0)
        {
            try
            {
                var theoResp = Calculate(new QueueCalcRequest
                {
                    Model = request.Model,
                    Servers = servers,
                    DisplayUnit = timeUnit,
                    Arrival = request.Arrival,
                    Service = request.Service
                });
                isStable = theoResp.IsStable;
                theoRho = theoResp.Results.FirstOrDefault(r => r.Key == "rho")?.Value;
                theoLq = theoResp.Results.FirstOrDefault(r => r.Key == "Lq")?.Value;
                theoWq = theoResp.Results.FirstOrDefault(r => r.Key == "Wq")?.Value;
                theoL = theoResp.Results.FirstOrDefault(r => r.Key == "L")?.Value;
                theoW = theoResp.Results.FirstOrDefault(r => r.Key == "W")?.Value;
                theoP0 = theoResp.Results.FirstOrDefault(r => r.Key == "p0")?.Value;
            }
            catch
            {
                // Ignore theoretical calculation error for comparison
            }
        }

        return new SimulationResponse
        {
            Model = request.Model,
            Servers = servers,
            CustomerCount = customerCount,
            TimeUnit = timeUnit,
            PriorityMode = isPriorityMode ? "Non-Preemptive Priority" : "FCFS",
            TotalSimulationTime = Math.Round(totalSimTime, 2),
            SimulatedUtilization = simUtil,
            ServerStats = serverStats,
            AvgWaitQueue = avgWq,
            AvgTimeSystem = avgW,
            AvgQueueLength = avgLq,
            AvgNumberSystem = avgL,
            AvgInterArrivalTime = avgInterArr,
            AvgServiceTime = avgSvc,
            MaxWaitTime = maxWait,
            MaxQueueLength = maxQueue,
            Throughput = throughput,
            CustomersWaitedCount = customersWaited,
            CustomersWaitedPercent = customersWaitedPct,
            PriorityStats = priorityStats,
            QueueStepHistory = queueSteps,
            Rows = rows,
            TheoreticalRho = theoRho,
            IsTheoreticalStable = isStable,
            TheoreticalLq = theoLq,
            TheoreticalWq = theoWq,
            TheoreticalL = theoL,
            TheoreticalW = theoW,
            TheoreticalP0 = theoP0
        };
    }

    private static void DispatchWaitingCustomers(
        double clock,
        int servers,
        double[] serverFreeAt,
        double[] serverBusyTime,
        int[] serverServedCount,
        double[] serverLastCustomerEnd,
        List<CustomerSimRecord> waitingQueue,
        List<SimulationTraceRow> completedList,
        List<QueueStepPoint> queueSteps,
        bool isPriorityMode)
    {
        while (waitingQueue.Count > 0)
        {
            // Find an available server (free at or before clock)
            int freeServer = -1;
            for (int s = 1; s <= servers; s++)
            {
                if (serverFreeAt[s] <= clock)
                {
                    freeServer = s;
                    break;
                }
            }

            if (freeServer == -1) break; // All servers are currently busy

            // Select customer to serve:
            // Non-preemptive priority: lowest priority number (1 > 2 > 3), then FCFS (earliest arrival)
            // FCFS mode: earliest arrival
            CustomerSimRecord selected;
            if (isPriorityMode)
            {
                selected = waitingQueue
                    .OrderBy(c => c.Priority)
                    .ThenBy(c => c.ArrivalTime)
                    .ThenBy(c => c.Id)
                    .First();
            }
            else
            {
                selected = waitingQueue
                    .OrderBy(c => c.ArrivalTime)
                    .ThenBy(c => c.Id)
                    .First();
            }

            waitingQueue.Remove(selected);

            double serviceStart = Math.Max(selected.ArrivalTime, serverFreeAt[freeServer]);
            double idleTime = Math.Max(0.0, Math.Round(serviceStart - serverLastCustomerEnd[freeServer], 2));
            double serviceEnd = Math.Round(serviceStart + selected.ServiceTime, 2);
            double waitInQueue = Math.Max(0.0, Math.Round(serviceStart - selected.ArrivalTime, 2));
            double timeInSystem = Math.Round(serviceEnd - selected.ArrivalTime, 2);

            serverFreeAt[freeServer] = serviceEnd;
            serverLastCustomerEnd[freeServer] = serviceEnd;
            serverBusyTime[freeServer] += selected.ServiceTime;
            serverServedCount[freeServer]++;

            completedList.Add(new SimulationTraceRow
            {
                CustomerId = selected.Id,
                RandomArrival = selected.RandomArrival,
                InterArrivalTime = selected.InterArrivalTime,
                ArrivalTime = selected.ArrivalTime,
                RandomService = selected.RandomService,
                ServiceTime = selected.ServiceTime,
                Priority = selected.Priority,
                PriorityName = GetPriorityName(selected.Priority),
                AssignedServer = freeServer,
                ServiceStartTime = serviceStart,
                ServiceEndTime = serviceEnd,
                WaitInQueue = waitInQueue,
                TimeInSystem = timeInSystem,
                ServerIdleTime = idleTime
            });

            // Record updated queue length
            queueSteps.Add(new QueueStepPoint { Time = serviceStart, QueueLength = waitingQueue.Count });
        }
    }

    private static double GenerateRandomVariate(string? dist, double mean, double sd, double? paramA, double? paramB, double u, Random rng)
    {
        var d = dist?.Trim().ToLowerInvariant() ?? "exponential";
        switch (d)
        {
            case "uniform":
                double a = paramA ?? Math.Max(0.0, mean - (sd > 0 ? Math.Sqrt(3.0) * sd : mean * 0.5));
                double b = paramB ?? (mean + (sd > 0 ? Math.Sqrt(3.0) * sd : mean * 0.5));
                if (b <= a) b = a + 1.0;
                return a + u * (b - a);

            case "deterministic":
                return paramA ?? mean;

            case "gamma":
                double k = (sd > 0 && mean > 0) ? Math.Pow(mean / sd, 2) : (paramA ?? 2.0);
                double theta = (sd > 0 && mean > 0) ? (Math.Pow(sd, 2) / mean) : (paramB ?? (mean / k));
                if (k <= 0) k = 1.0;
                if (theta <= 0) theta = 1.0;
                return SampleGamma(k, theta, rng);

            case "empirical":
                // Resample from empirical baseline with perturbation
                double z = SampleStandardNormal(rng);
                double val = mean + z * (sd > 0 ? sd : 10.0);
                return Math.Max(0.5, val);

            case "exponential":
            default:
                // Inverse transform sampling: -ln(1 - U) / lambda = -ln(1 - U) * mean
                return -Math.Log(1.0 - u) * mean;
        }
    }

    private static double SampleGamma(double k, double theta, Random rng)
    {
        // Marsaglia & Tsang (2000) method
        if (k < 1.0)
        {
            double u = rng.NextDouble();
            return SampleGamma(k + 1.0, theta, rng) * Math.Pow(u, 1.0 / k);
        }

        double d = k - (1.0 / 3.0);
        double c = 1.0 / Math.Sqrt(9.0 * d);

        while (true)
        {
            double z = SampleStandardNormal(rng);
            double v = 1.0 + c * z;
            if (v <= 0) continue;
            v = v * v * v;
            double u = rng.NextDouble();
            if (u < 1.0 - 0.0331 * z * z * z * z)
                return d * v * theta;
            if (Math.Log(u) < 0.5 * z * z + d - d * v + d * Math.Log(v))
                return d * v * theta;
        }
    }

    private static double SampleStandardNormal(Random rng)
    {
        // Box-Muller transform
        double u1 = Math.Clamp(rng.NextDouble(), 1e-7, 1.0 - 1e-7);
        double u2 = Math.Clamp(rng.NextDouble(), 1e-7, 1.0 - 1e-7);
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    private static string GetPriorityName(int priority) => priority switch
    {
        1 => "High",
        2 => "Normal",
        3 => "Low",
        _ => "Normal"
    };

    private static (double Mean, double Sd) ReadSide(DistributionInput? side, string name, string displayUnit, bool needSd)
    {
        if (side == null || !Units.TryGetValue(side.Unit ?? string.Empty, out var inputUnitSeconds))
        {
            throw new ArgumentException($"{name}: choose a valid time unit.");
        }

        if (side.Value is not > 0)
        {
            throw new ArgumentException($"{name}: the value must be greater than 0.");
        }

        if (needSd && side.Sd is not >= 0)
        {
            throw new ArgumentException($"{name}: enter the standard deviation (0 or more).");
        }

        var isRate = string.Equals(side.Type, "rate", StringComparison.OrdinalIgnoreCase);
        var meanSec = isRate ? (inputUnitSeconds / side.Value.Value) : (side.Value.Value * inputUnitSeconds);
        var sdSec = (side.Sd ?? 0.0) * inputUnitSeconds;

        var displayUnitSeconds = Units[displayUnit];
        return (meanSec / displayUnitSeconds, sdSec / displayUnitSeconds);
    }

    private static string F(double x) => Math.Round(x, 4).ToString(CultureInfo.InvariantCulture);

    private class CustomerSimRecord
    {
        public int Id { get; set; }
        public double? RandomArrival { get; set; }
        public double InterArrivalTime { get; set; }
        public double ArrivalTime { get; set; }
        public double? RandomService { get; set; }
        public double ServiceTime { get; set; }
        public int Priority { get; set; } = 2;
    }
}
