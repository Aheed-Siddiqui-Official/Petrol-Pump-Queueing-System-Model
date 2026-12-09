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

    // ------------------------------------------------------------------------
    // 1. Analytical Queueing Calculator
    // Supports: M/M/1, M/M/c, M/G/1, M/G/c, G/G/1, G/G/c (c >= 1)
    // ------------------------------------------------------------------------
    public QueueCalcResponse Calculate(QueueCalcRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var rawModel = request.Model?.Trim().ToUpperInvariant() ?? "MM1";
        var c = Math.Clamp(request.Servers, 1, 100);

        // Normalize model string
        string model = NormalizeModelName(rawModel, c);

        var displayUnit = request.DisplayUnit?.Trim().ToLowerInvariant() ?? "minutes";
        if (!Units.TryGetValue(displayUnit, out _))
        {
            throw new ArgumentException("Unknown display unit. Supported units: seconds, minutes, hours.");
        }
        if (request.WaitThreshold is < 0)
        {
            throw new ArgumentException("Target wait threshold must be 0 or greater.");
        }
        double targetT = request.WaitThreshold ?? 1.0;

        var arr = ReadSide(request.Arrival, "Arrival", displayUnit, model.StartsWith("GG"));
        var svc = ReadSide(request.Service, "Service", displayUnit, model != "MM1" && model != "MMC");

        var one = UnitSingular[displayUnit];
        var lambda = 1.0 / arr.Mean;
        var mu = 1.0 / svc.Mean;
        var r = lambda / mu; // traffic intensity (offered load)
        var rho = r / c;    // server utilization

        if (rho >= 1.0)
        {
            return new QueueCalcResponse
            {
                Model = model,
                Servers = c,
                IsStable = false,
                Warning = $"System is unstable: utilization ρ = {F(rho)} ≥ 1.0. Arrival rate exceeds total service capacity ({c} × {F(mu)} = {F(c * mu)}/{one}). Finite-horizon simulation is available in Tab 2.",
                Results = new List<QueueMetricItem>
                {
                    new() { Key = "rho", Label = "Utilization (ρ)", Value = Math.Round(rho, 4), Unit = string.Empty }
                }
            };
        }

        double lq, wq, p0;
        double? exactWaitProb = null;

        switch (model)
        {
            case "MM1":
                p0 = 1.0 - rho;
                lq = Math.Pow(rho, 2) / (1.0 - rho);
                exactWaitProb = rho;
                break;

            case "MMC":
                var (p0Mmc, erlangC) = CalculateErlangC(c, r, rho);
                p0 = p0Mmc;
                lq = (erlangC * rho) / (1.0 - rho);
                exactWaitProb = erlangC;
                break;

            case "MG1": // Pollaczek-Khinchine Formula
                p0 = 1.0 - rho;
                var varS = Math.Pow(svc.Sd, 2);
                lq = (Math.Pow(lambda, 2) * varS + Math.Pow(rho, 2)) / (2.0 * (1.0 - rho));
                break;

            case "MGC": // Lee-Longton Approximation
                var (p0Mgc, erlangCMgc) = CalculateErlangC(c, r, rho);
                p0 = p0Mgc;
                var cs2Mgc = Math.Pow(svc.Sd / svc.Mean, 2);
                lq = ((erlangCMgc * rho) / (1.0 - rho)) * ((1.0 + cs2Mgc) / 2.0);
                break;

            case "GG1": // Kingman / Sakasegawa Single-Server Approximation
                p0 = 1.0 - rho;
                var ca2Gg1 = Math.Pow(arr.Sd / arr.Mean, 2);
                var cs2Gg1 = Math.Pow(svc.Sd / svc.Mean, 2);
                var wqGg1 = (rho / (1.0 - rho)) * ((ca2Gg1 + cs2Gg1) / 2.0) * svc.Mean;
                lq = lambda * wqGg1;
                break;

            case "GGC": // Sakasegawa Multi-Server Approximation
                var ca2Ggc = Math.Pow(arr.Sd / arr.Mean, 2);
                var cs2Ggc = Math.Pow(svc.Sd / svc.Mean, 2);
                var exponent = Math.Sqrt(2.0 * (c + 1.0));
                lq = (Math.Pow(rho, exponent) / (1.0 - rho)) * ((ca2Ggc + cs2Ggc) / 2.0);
                var (p0Ggc, _) = CalculateErlangC(c, r, rho);
                p0 = p0Ggc;
                break;

            default:
                throw new ArgumentException("Unknown queue model.");
        }

        wq = lq / lambda;
        var w = wq + (1.0 / mu);
        var l = lambda * w;

        var results = new List<QueueMetricItem>
        {
            new() { Key = "rho", Label = "Utilization (ρ)", Value = Math.Round(rho, 4), Unit = string.Empty },
            new() { Key = "Lq", Label = "Mean Number in Queue (Lq)", Value = Math.Round(lq, 4), Unit = string.Empty },
            new() { Key = "Wq", Label = "Mean Wait in Queue (Wq)", Value = Math.Round(wq, 4), Unit = displayUnit },
            new() { Key = "L", Label = "Mean Number in System (L)", Value = Math.Round(l, 4), Unit = string.Empty },
            new() { Key = "W", Label = "Mean Wait in System (W)", Value = Math.Round(w, 4), Unit = displayUnit },
            new() { Key = "p0", Label = "Idle Probability (P0)", Value = Math.Round(p0, 4), Unit = string.Empty }
        };

        var stateDistributions = new List<ProbabilityBin>();
        string cdfNote;
        if (exactWaitProb.HasValue)
        {
            double cProb = exactWaitProb.Value;
            double pNoWait = 1.0 - cProb;
            double cumWaitProb = 1.0 - cProb * Math.Exp(-(c * mu - lambda) * targetT);
            results.Add(new QueueMetricItem { Key = "pNoWait", Label = "No-Wait Prob P(Wq = 0)", Value = Math.Round(pNoWait, 4), Unit = string.Empty });
            results.Add(new QueueMetricItem { Key = "cumWait", Label = $"Cum. Wait CDF P(Wq ≤ {F(targetT)} {one})", Value = Math.Round(cumWaitProb, 4), Unit = string.Empty });
            stateDistributions = BuildMarkovStateDistribution(c, r, p0);
            cdfNote = $"Exact Markovian steady-state system-size CDF P(N ≤ n) and delay CDF F(t) = 1 - C·exp(-(cμ - λ)t) evaluated at t = {F(targetT)} {one}.";
        }
        else
        {
            cdfNote = "General (G) analytical models provide moment-based averages (Lq, Wq, L, W) only. Use Tab 2 Discrete-Event Simulator for empirical cumulative probabilities P(Q ≤ q) and P(D ≤ t).";
        }

        return new QueueCalcResponse
        {
            Model = model,
            Servers = c,
            IsStable = true,
            Results = results,
            StateDistributions = stateDistributions,
            CdfNote = cdfNote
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
    // 2. Unified Discrete-Event Simulation Engine (Averill Law Ch. 1 Design)
    // Components: Initialize, Timing, UpdateTimeAvgStats, Arrive, Depart, Report
    // Supports: All 6 models, c >= 1 servers, FCFS/Priority, 3 Stopping Rules, R replications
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
        var model = NormalizeModelName(request.Model?.Trim().ToUpperInvariant() ?? "MM1", servers);
        request.Model = model;
        var stoppingRule = NormalizeStoppingRule(request.StoppingRule);
        var targetCount = Math.Clamp(request.CustomerCount, 1, 2000);
        double timeEnd = 480.0;
        if (stoppingRule == "FixedTime")
        {
            if (request.TimeEnd is <= 0)
                throw new ArgumentException("Fixed simulation run length (TimeEnd) must be greater than 0.");
            timeEnd = request.TimeEnd ?? 480.0;
        }

        var hasManual = request.ManualCustomers != null && request.ManualCustomers.Count > 0;
        var isPriorityMode = string.Equals(request.PriorityMode, "Priority", StringComparison.OrdinalIgnoreCase);
        var firstArrivalAtZero = string.Equals(request.FirstArrivalMode, "AtZero", StringComparison.OrdinalIgnoreCase);
        var randomIdleServer = string.Equals(request.ServerSelectionRule, "Random", StringComparison.OrdinalIgnoreCase);
        var replications = hasManual ? 1 : Math.Clamp(request.Replications, 1, 50);
        double defaultThreshold = timeUnit == "seconds" ? 60.0 : (timeUnit == "hours" ? 1.0 / 60.0 : 1.0);
        double delayThreshold = request.DelayThreshold is >= 0 ? request.DelayThreshold.Value : defaultThreshold;

        (double Mean, double Sd)? arrParams = null;
        (double Mean, double Sd)? svcParams = null;
        if (!hasManual)
        {
            arrParams = ReadSide(request.Arrival, "Arrival", timeUnit, false);
            svcParams = ReadSide(request.Service, "Service", timeUnit, false);
        }

        var repSummaries = new List<ReplicationSummary>();
        SimulationResponse? primaryResult = null;

        for (int rep = 1; rep <= replications; rep++)
        {
            var rng = request.Seed.HasValue
                ? new Random(unchecked(request.Seed.Value + (rep - 1) * 7919))
                : new Random();

            var run = RunSingleReplication(
                request, timeUnit, servers, stoppingRule, targetCount, timeEnd,
                isPriorityMode, firstArrivalAtZero, randomIdleServer, delayThreshold,
                arrParams, svcParams, rng);

            repSummaries.Add(new ReplicationSummary
            {
                Replication = rep,
                CustomersDelayed = run.NumCustsDelayed,
                TotalTime = run.TotalSimulationTime,
                AvgDelayQueue = run.AvgWaitQueue,
                AvgQueueLength = run.AvgQueueLength,
                AvgTimeSystem = run.AvgTimeSystem,
                Utilization = run.SimulatedUtilization
            });

            if (rep == 1) primaryResult = run;
        }

        var result = primaryResult!;
        result.Replications = replications;
        if (replications > 1)
        {
            result.ReplicationResults = repSummaries;
            result.ReplicationStats = ComputeReplicationAggregate(repSummaries);
        }

        // Theoretical Steady-State Comparison (FIFO baseline when arrival and service means provided)
        if (!hasManual && request.Arrival?.Value > 0 && request.Service?.Value > 0)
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
                result.IsTheoreticalStable = theoResp.IsStable;
                result.TheoreticalRho = theoResp.Results.FirstOrDefault(r => r.Key == "rho")?.Value;
                result.TheoreticalLq = theoResp.Results.FirstOrDefault(r => r.Key == "Lq")?.Value;
                result.TheoreticalWq = theoResp.Results.FirstOrDefault(r => r.Key == "Wq")?.Value;
                result.TheoreticalL = theoResp.Results.FirstOrDefault(r => r.Key == "L")?.Value;
                result.TheoreticalW = theoResp.Results.FirstOrDefault(r => r.Key == "W")?.Value;
                result.TheoreticalP0 = theoResp.Results.FirstOrDefault(r => r.Key == "p0")?.Value;
            }
            catch
            {
                // Ignore theoretical comparison errors for custom distributions
            }
        }

        return result;
    }

    private SimulationResponse RunSingleReplication(
        SimulationRequest request,
        string timeUnit,
        int servers,
        string stoppingRule,
        int targetCount,
        double timeEnd,
        bool isPriorityMode,
        bool firstArrivalAtZero,
        bool randomIdleServer,
        double delayThreshold,
        (double Mean, double Sd)? arrParams,
        (double Mean, double Sd)? svcParams,
        Random rng)
    {
        // Initialization Routine (Law Fig. 1.12): clock = 0, system state empty & idle, event list initialized
        double simTime = 0.0;
        double timeLastEvent = 0.0;

        var serverCust = new CustomerSimRecord?[servers + 1];
        var serverFreeAt = new double[servers + 1];
        var serverLastEnd = new double[servers + 1];
        var serverBusyArea = new double[servers + 1];
        var serverServed = new int[servers + 1];
        Array.Fill(serverFreeAt, double.MaxValue);

        var waitingQueue = new List<CustomerSimRecord>();
        var queueSteps = new List<QueueStepPoint> { new() { Time = 0.0, QueueLength = 0 } };
        var traceRows = new Dictionary<int, SimulationTraceRow>();

        double areaNumInQ = 0.0;       // Integral of Q(t) dt (Eq. 1.4)
        double areaNumInSys = 0.0;     // Integral of L(t) dt (Prob. 1.3)
        double areaServerStatus = 0.0; // Integral of busy servers dt (Eq. 1.6)
        double totalOfDelays = 0.0;
        int numCustsDelayed = 0;
        int excessDelayCount = 0;
        int zeroWaitCount = 0;
        int maxQueueLen = 0;
        int arrivedCount = 0;
        var queueStateTime = new Dictionary<int, double>();
        var delaySamples = new List<double>();
        int departedCount = 0;
        double sumInterArrival = 0.0;
        int interArrivalCount = 0;

        // Manual customer stream vs live stochastic next-event stream
        List<CustomerSimRecord>? manualQueue = null;
        int manualIdx = 0;
        double nextArrivalTime = double.MaxValue;
        double? pendingArrRand = null;
        double pendingIA = 0.0;

        if (request.ManualCustomers != null && request.ManualCustomers.Count > 0)
        {
            var sorted = request.ManualCustomers.OrderBy(c => c.ArrivalTime).ThenBy(c => c.Id).ToList();
            manualQueue = new List<CustomerSimRecord>(sorted.Count);
            for (int i = 0; i < sorted.Count; i++)
            {
                var mc = sorted[i];
                double ia = i == 0 ? mc.ArrivalTime : mc.ArrivalTime - sorted[i - 1].ArrivalTime;
                manualQueue.Add(new CustomerSimRecord
                {
                    Id = mc.Id,
                    InterArrivalTime = ia,
                    ArrivalTime = mc.ArrivalTime,
                    ServiceTime = Math.Max(1e-6, mc.ServiceTime),
                    Priority = Math.Clamp(mc.Priority, 1, 3),
                    HasManualService = true
                });
            }
            if (stoppingRule == "CustomersCompleted") targetCount = manualQueue.Count;
            nextArrivalTime = manualQueue[0].ArrivalTime;
        }
        else if (firstArrivalAtZero)
        {
            nextArrivalTime = 0.0;
            pendingArrRand = null;
            pendingIA = 0.0;
        }
        else
        {
            double u1 = NextUnitUniform(rng);
            double ia1 = SamplePositiveVariate(request.Arrival?.DistType, arrParams!.Value.Mean, arrParams.Value.Sd, request.Arrival?.ParamA, request.Arrival?.ParamB, u1, rng);
            nextArrivalTime = ia1;
            pendingArrRand = u1;
            pendingIA = ia1;
        }

        double endSimEventTime = stoppingRule == "FixedTime" ? timeEnd : double.MaxValue;

        // Local helper matching Law's update_time_avg_stats() (Fig. 1.17): integrate BEFORE updating state
        void UpdateTimeAvgStats(double newClock)
        {
            double dt = newClock - timeLastEvent;
            if (dt <= 0.0) return;

            int busyCount = 0;
            for (int s = 1; s <= servers; s++)
            {
                if (serverCust[s] != null)
                {
                    busyCount++;
                    serverBusyArea[s] += dt;
                }
            }

            int qLen = waitingQueue.Count;
            queueStateTime[qLen] = queueStateTime.TryGetValue(qLen, out var qAcc) ? qAcc + dt : dt;
            areaNumInQ += qLen * dt;
            areaNumInSys += (qLen + busyCount) * dt;
            areaServerStatus += busyCount * dt;
            timeLastEvent = newClock;
        }

        bool stopSimulation = false;
        while (!stopSimulation)
        {
            // Timing Routine (Law Fig. 1.13): find smallest timestamp in event list
            double minEventTime = Math.Min(nextArrivalTime, endSimEventTime);
            for (int s = 1; s <= servers; s++)
            {
                if (serverFreeAt[s] < minEventTime) minEventTime = serverFreeAt[s];
            }

            if (minEventTime >= double.MaxValue * 0.5) break;

            // Advance simulation clock and integrate continuous-time statistics first
            simTime = minEventTime;
            UpdateTimeAvgStats(simTime);

            // End-Simulation Event (Law Sec. 1.4.6 / Sec. 1.5.2 priority on exact tie)
            if (stoppingRule == "FixedTime" && simTime >= endSimEventTime - 1e-12)
            {
                break;
            }

            // 1. Process Departures due at simTime
            for (int s = 1; s <= servers; s++)
            {
                if (serverCust[s] != null && serverFreeAt[s] <= simTime + 1e-12)
                {
                    var doneCust = serverCust[s]!;
                    traceRows[doneCust.Id].Status = "Completed";
                    serverCust[s] = null;
                    serverFreeAt[s] = double.MaxValue;
                    serverLastEnd[s] = simTime;
                    departedCount++;
                }
            }

            // 2. Process Arrivals due at simTime
            while (nextArrivalTime <= simTime + 1e-12)
            {
                CustomerSimRecord arriving;
                if (manualQueue != null)
                {
                    arriving = manualQueue[manualIdx++];
                    arrivedCount++;
                    if (arrivedCount > 1 || arriving.InterArrivalTime > 0)
                    {
                        sumInterArrival += arriving.InterArrivalTime;
                        interArrivalCount++;
                    }
                    nextArrivalTime = manualIdx < manualQueue.Count ? manualQueue[manualIdx].ArrivalTime : double.MaxValue;
                }
                else
                {
                    arrivedCount++;
                    int prio = 2;
                    if (isPriorityMode)
                    {
                        double pRoll = rng.NextDouble();
                        prio = pRoll < 0.20 ? 1 : (pRoll < 0.80 ? 2 : 3);
                    }

                    arriving = new CustomerSimRecord
                    {
                        Id = arrivedCount,
                        RandomArrival = pendingArrRand,
                        InterArrivalTime = pendingIA,
                        ArrivalTime = simTime,
                        Priority = prio
                    };
                    if (pendingArrRand.HasValue)
                    {
                        sumInterArrival += pendingIA;
                        interArrivalCount++;
                    }

                    // Schedule next arrival if horizon / customer limit permits
                    if (stoppingRule == "CustomersCompleted" && arrivedCount >= targetCount)
                    {
                        nextArrivalTime = double.MaxValue;
                    }
                    else
                    {
                        double uNext = NextUnitUniform(rng);
                        double iaNext = SamplePositiveVariate(request.Arrival?.DistType, arrParams!.Value.Mean, arrParams.Value.Sd, request.Arrival?.ParamA, request.Arrival?.ParamB, uNext, rng);
                        pendingArrRand = uNext;
                        pendingIA = iaNext;
                        nextArrivalTime = simTime + iaNext;
                    }
                }

                waitingQueue.Add(arriving);
            }

            // 3. Dispatch Waiting Customers to Idle Servers (FCFS or Non-Preemptive Priority)
            while (waitingQueue.Count > 0)
            {
                int freeServer = SelectIdleServer(servers, serverCust, randomIdleServer, rng);
                if (freeServer == -1) break;

                CustomerSimRecord selected = isPriorityMode
                    ? waitingQueue.OrderBy(c => c.Priority).ThenBy(c => c.ArrivalTime).ThenBy(c => c.Id).First()
                    : waitingQueue.OrderBy(c => c.ArrivalTime).ThenBy(c => c.Id).First();

                waitingQueue.Remove(selected);

                double wait = Math.Max(0.0, simTime - selected.ArrivalTime);
                double idle = Math.Max(0.0, simTime - serverLastEnd[freeServer]);

                // Service time is drawn upon entering service (Law Sec. 1.4.2)
                double svcTime;
                double? rSvc = null;
                if (selected.HasManualService)
                {
                    svcTime = selected.ServiceTime;
                }
                else
                {
                    rSvc = NextUnitUniform(rng);
                    svcTime = SamplePositiveVariate(request.Service?.DistType, svcParams!.Value.Mean, svcParams.Value.Sd, request.Service?.ParamA, request.Service?.ParamB, rSvc.Value, rng);
                }

                double endTime = simTime + svcTime;
                double turnaround = wait + svcTime;

                serverCust[freeServer] = selected;
                serverFreeAt[freeServer] = endTime;
                serverServed[freeServer]++;

                numCustsDelayed++;
                totalOfDelays += wait;
                delaySamples.Add(wait);
                if (wait <= 1e-9) zeroWaitCount++;
                if (wait > delayThreshold) excessDelayCount++;

                traceRows[selected.Id] = new SimulationTraceRow
                {
                    CustomerId = selected.Id,
                    RandomArrival = selected.RandomArrival.HasValue ? Math.Round(selected.RandomArrival.Value, 4) : null,
                    InterArrivalTime = Math.Round(selected.InterArrivalTime, 4),
                    ArrivalTime = Math.Round(selected.ArrivalTime, 4),
                    RandomService = rSvc.HasValue ? Math.Round(rSvc.Value, 4) : null,
                    ServiceTime = Math.Round(svcTime, 4),
                    Priority = selected.Priority,
                    PriorityName = GetPriorityName(selected.Priority),
                    AssignedServer = freeServer,
                    ServiceStartTime = Math.Round(simTime, 4),
                    ServiceEndTime = Math.Round(endTime, 4),
                    WaitInQueue = Math.Round(wait, 4),
                    TimeInSystem = Math.Round(turnaround, 4),
                    ServerIdleTime = Math.Round(idle, 4),
                    Status = "In Service"
                };

                // Law Sec. 1.4.1 stopping rule: stop once n-th customer enters service
                if (stoppingRule == "DelaysCompleted" && numCustsDelayed >= targetCount)
                {
                    stopSimulation = true;
                    break;
                }
            }

            maxQueueLen = Math.Max(maxQueueLen, waitingQueue.Count);
            RecordQueueStep(queueSteps, simTime, waitingQueue.Count);

            if (stoppingRule == "CustomersCompleted" && departedCount >= targetCount)
            {
                break;
            }
        }

        // Extend queue step curve smoothly to terminal clock T (Law Fig. 1.5)
        RecordQueueStep(queueSteps, simTime, waitingQueue.Count, forceAppendAtEnd: true);

        // Include customers still in queue at terminal clock (in DelaysCompleted or FixedTime runs)
        int remainingInQueue = waitingQueue.Count;
        foreach (var qCust in waitingQueue)
        {
            double partialWait = Math.Max(0.0, simTime - qCust.ArrivalTime);
            traceRows[qCust.Id] = new SimulationTraceRow
            {
                CustomerId = qCust.Id,
                RandomArrival = qCust.RandomArrival.HasValue ? Math.Round(qCust.RandomArrival.Value, 4) : null,
                InterArrivalTime = Math.Round(qCust.InterArrivalTime, 4),
                ArrivalTime = Math.Round(qCust.ArrivalTime, 4),
                RandomService = null,
                ServiceTime = 0.0,
                Priority = qCust.Priority,
                PriorityName = GetPriorityName(qCust.Priority),
                AssignedServer = 0,
                ServiceStartTime = Math.Round(simTime, 4),
                ServiceEndTime = Math.Round(simTime, 4),
                WaitInQueue = Math.Round(partialWait, 4),
                TimeInSystem = Math.Round(partialWait, 4),
                ServerIdleTime = 0.0,
                Status = "In Queue"
            };
        }

        int remainingInService = 0;
        for (int s = 1; s <= servers; s++)
        {
            if (serverCust[s] != null) remainingInService++;
        }

        var rows = traceRows.Values.OrderBy(r => r.CustomerId).ToList();
        double denomTime = simTime > 0.0 ? simTime : 1.0;

        var serverStats = new List<ServerStat>();
        for (int s = 1; s <= servers; s++)
        {
            double busy = Math.Round(serverBusyArea[s], 4);
            double idle = Math.Round(Math.Max(0.0, simTime - serverBusyArea[s]), 4);
            double util = simTime > 0.0 ? Math.Round(serverBusyArea[s] / simTime, 4) : 0.0;
            serverStats.Add(new ServerStat
            {
                ServerId = s,
                BusyTime = busy,
                IdleTime = idle,
                Utilization = util,
                CustomersServed = serverServed[s]
            });
        }

        double simUtil = simTime > 0.0 ? Math.Round(areaServerStatus / (servers * simTime), 4) : 0.0;
        double avgWq = numCustsDelayed > 0 ? Math.Round(totalOfDelays / numCustsDelayed, 4) : 0.0;
        var startedOrDoneRows = rows.Where(r => r.Status != "In Queue").ToList();
        var completedRows = rows.Where(r => r.Status == "Completed").ToList();
        double avgW = completedRows.Count > 0
            ? Math.Round(completedRows.Average(r => r.TimeInSystem), 4)
            : (startedOrDoneRows.Count > 0 ? Math.Round(startedOrDoneRows.Average(r => r.TimeInSystem), 4) : 0.0);
        double? indirectW = svcParams.HasValue ? Math.Round(avgWq + svcParams.Value.Mean, 4) : null;

        double avgLq = simTime > 0.0 ? Math.Round(areaNumInQ / simTime, 4) : 0.0;
        double avgL = simTime > 0.0 ? Math.Round(areaNumInSys / simTime, 4) : 0.0;
        double avgSvc = startedOrDoneRows.Count > 0 ? Math.Round(startedOrDoneRows.Average(r => r.ServiceTime), 4) : 0.0;
        double avgInterArr = interArrivalCount > 0 ? Math.Round(sumInterArrival / interArrivalCount, 4) : 0.0;
        double maxWait = rows.Count > 0 ? Math.Round(rows.Max(r => r.WaitInQueue), 4) : 0.0;
        double maxTimeSys = rows.Count > 0 ? Math.Round(rows.Max(r => r.TimeInSystem), 4) : 0.0;
        double throughput = Math.Round(departedCount / denomTime, 4);
        int waitedCount = startedOrDoneRows.Count(r => r.WaitInQueue > 1e-6) + remainingInQueue;
        int waitDenom = Math.Max(1, rows.Count);
        double waitedPct = Math.Round((double)waitedCount / waitDenom * 100.0, 1);
        double excessDelayProp = numCustsDelayed > 0 ? Math.Round((double)excessDelayCount / numCustsDelayed, 4) : 0.0;
        double cumDelayProp = Math.Round(1.0 - excessDelayProp, 4);
        double zeroWaitProb = numCustsDelayed > 0 ? Math.Round((double)zeroWaitCount / numCustsDelayed, 4) : 1.0;
        var queueStateDist = BuildQueueStateDistribution(queueStateTime, simTime);
        var delayDist = BuildDelayDistribution(delaySamples, delayThreshold);

        var priorityStats = new List<PriorityStat>();
        if (isPriorityMode)
        {
            for (int p = 1; p <= 3; p++)
            {
                var pRows = startedOrDoneRows.Where(r => r.Priority == p).ToList();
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

        return new SimulationResponse
        {
            Model = request.Model,
            Servers = servers,
            CustomerCount = rows.Count,
            TimeUnit = timeUnit,
            PriorityMode = isPriorityMode ? "Non-Preemptive Priority" : "FCFS",
            StoppingRule = stoppingRule,
            FirstArrivalMode = firstArrivalAtZero ? "AtZero" : "AfterFirstInterArrival",
            ServerSelectionRule = randomIdleServer ? "Random" : "LowestId",
            Replications = 1,
            TotalSimulationTime = Math.Round(simTime, 4),
            SimulatedUtilization = simUtil,
            ServerStats = serverStats,
            AvgWaitQueue = avgWq,
            AvgTimeSystem = avgW,
            IndirectAvgTimeSystem = indirectW,
            AvgQueueLength = avgLq,
            AvgNumberSystem = avgL,
            AvgInterArrivalTime = avgInterArr,
            AvgServiceTime = avgSvc,
            MaxWaitTime = maxWait,
            MaxTimeSystem = maxTimeSys,
            MaxQueueLength = maxQueueLen,
            Throughput = throughput,
            CustomersWaitedCount = waitedCount,
            CustomersWaitedPercent = waitedPct,
            NumCustsDelayed = numCustsDelayed,
            CustomersArrived = arrivedCount,
            RemainingInQueue = remainingInQueue,
            RemainingInService = remainingInService,
            DelayThreshold = Math.Round(delayThreshold, 4),
            ExcessDelayProportion = excessDelayProp,
            CumulativeDelayProportion = cumDelayProp,
            ZeroWaitProbability = zeroWaitProb,
            QueueStateDistribution = queueStateDist,
            DelayDistribution = delayDist,
            PriorityStats = priorityStats,
            QueueStepHistory = queueSteps,
            Rows = rows
        };
    }

    private static string NormalizeStoppingRule(string? rule)
    {
        var r = rule?.Trim() ?? string.Empty;
        if (r.Equals("DelaysCompleted", StringComparison.OrdinalIgnoreCase)) return "DelaysCompleted";
        if (r.Equals("FixedTime", StringComparison.OrdinalIgnoreCase)) return "FixedTime";
        return "CustomersCompleted";
    }

    private List<ProbabilityBin> BuildMarkovStateDistribution(int c, double r, double p0)
    {
        var list = new List<ProbabilityBin>();
        double pn = p0;
        double cum = 0.0;
        const int maxStates = 10;

        for (int n = 0; n <= maxStates; n++)
        {
            if (n > 0) pn *= (n < c) ? (r / n) : (r / c);
            cum = Math.Min(1.0, cum + pn);
            list.Add(new ProbabilityBin
            {
                Label = $"N = {n}",
                Probability = Math.Round(pn, 4),
                CumulativeProbability = Math.Round(cum, 4),
                ComplementProbability = Math.Round(Math.Max(0.0, 1.0 - cum), 4)
            });
            if (cum >= 0.9999) break;
        }

        if (cum < 0.9999)
        {
            list.Add(new ProbabilityBin
            {
                Label = $"N ≥ {maxStates + 1}",
                Probability = Math.Round(Math.Max(0.0, 1.0 - cum), 4),
                CumulativeProbability = 1.0,
                ComplementProbability = 0.0
            });
        }
        else if (list.Count > 0)
        {
            list[^1].CumulativeProbability = 1.0;
            list[^1].ComplementProbability = 0.0;
        }

        return list;
    }

    private static List<ProbabilityBin> BuildQueueStateDistribution(Dictionary<int, double> stateTime, double totalTime)
    {
        if (totalTime <= 0.0 || stateTime.Count == 0)
        {
            return new List<ProbabilityBin>
            {
                new() { Label = "Q = 0", Probability = 1.0, CumulativeProbability = 1.0, ComplementProbability = 0.0 }
            };
        }

        int maxQ = stateTime.Keys.Max();
        const int cap = 10;
        int limit = Math.Min(maxQ, cap);
        var list = new List<ProbabilityBin>();
        double cum = 0.0;

        for (int q = 0; q <= limit; q++)
        {
            double p = (stateTime.TryGetValue(q, out var dt) ? dt : 0.0) / totalTime;
            cum = Math.Min(1.0, cum + p);
            list.Add(new ProbabilityBin
            {
                Label = $"Q = {q}",
                Probability = Math.Round(p, 4),
                CumulativeProbability = Math.Round(cum, 4),
                ComplementProbability = Math.Round(Math.Max(0.0, 1.0 - cum), 4)
            });
        }

        if (maxQ > cap)
        {
            double tailDt = stateTime.Where(kv => kv.Key > cap).Sum(kv => kv.Value);
            double tailP = tailDt / totalTime;
            list.Add(new ProbabilityBin
            {
                Label = $"Q ≥ {cap + 1}",
                Probability = Math.Round(tailP, 4),
                CumulativeProbability = 1.0,
                ComplementProbability = 0.0
            });
        }
        else if (list.Count > 0)
        {
            list[^1].CumulativeProbability = 1.0;
            list[^1].ComplementProbability = 0.0;
        }

        return list;
    }

    private static List<ProbabilityBin> BuildDelayDistribution(List<double> delays, double threshold)
    {
        if (delays.Count == 0)
        {
            return new List<ProbabilityBin>
            {
                new() { Label = "D = 0 (No Wait)", Probability = 1.0, CumulativeProbability = 1.0, ComplementProbability = 0.0 }
            };
        }

        double maxD = delays.Max();
        var rawLimits = new List<double> { 0.0 };
        if (maxD > 1e-6)
        {
            rawLimits.Add(maxD * 0.25);
            rawLimits.Add(maxD * 0.50);
            rawLimits.Add(maxD * 0.75);
            if (threshold > 1e-6 && threshold < maxD - 1e-6) rawLimits.Add(threshold);
            rawLimits.Add(maxD);
        }

        var distinct = rawLimits
            .Where(x => x >= 0.0 && x <= maxD + 1e-9)
            .OrderBy(x => x)
            .Aggregate(new List<double>(), (acc, val) =>
            {
                bool keepExactThreshold = threshold > 1e-6 && Math.Abs(val - threshold) < 1e-6;
                if (acc.Count == 0 || val - acc[^1] > Math.Max(1e-6, maxD * 0.05) || keepExactThreshold)
                    acc.Add(val);
                return acc;
            });

        if (distinct.Count == 0 || maxD - distinct[^1] > 1e-6) distinct.Add(maxD);

        var list = new List<ProbabilityBin>();
        double prevCum = 0.0;
        foreach (double limit in distinct)
        {
            int count = delays.Count(d => d <= limit + 1e-9);
            double cum = (double)count / delays.Count;
            double prob = Math.Max(0.0, cum - prevCum);
            prevCum = cum;
            list.Add(new ProbabilityBin
            {
                Label = limit <= 1e-9 ? "D = 0 (No Wait)" : $"D ≤ {F(limit)}",
                Probability = Math.Round(prob, 4),
                CumulativeProbability = Math.Round(cum, 4),
                ComplementProbability = Math.Round(Math.Max(0.0, 1.0 - cum), 4)
            });
        }

        if (list.Count > 0)
        {
            list[^1].CumulativeProbability = 1.0;
            list[^1].ComplementProbability = 0.0;
        }
        return list;
    }

    private static string NormalizeModelName(string rawModel, int c) => rawModel switch
    {
        "MM1" or "MMC" => c > 1 ? "MMC" : "MM1",
        "MG1" or "MGC" => c > 1 ? "MGC" : "MG1",
        "GG1" or "GGC" => c > 1 ? "GGC" : "GG1",
        _ => throw new ArgumentException($"Unknown queue model '{rawModel}'. Supported models: M/M/1, M/M/c, M/G/1, M/G/c, G/G/1, G/G/c.")
    };

    private static int SelectIdleServer(int servers, CustomerSimRecord?[] serverCust, bool randomIdleServer, Random rng)
    {
        if (!randomIdleServer)
        {
            for (int s = 1; s <= servers; s++)
            {
                if (serverCust[s] == null) return s;
            }
            return -1;
        }

        Span<int> idle = stackalloc int[servers];
        int count = 0;
        for (int s = 1; s <= servers; s++)
        {
            if (serverCust[s] == null) idle[count++] = s;
        }
        return count == 0 ? -1 : idle[rng.Next(count)];
    }

    private static void RecordQueueStep(List<QueueStepPoint> steps, double time, int qLen, bool forceAppendAtEnd = false)
    {
        double t = Math.Round(time, 4);
        var last = steps[^1];
        if (Math.Abs(last.Time - t) < 1e-9)
        {
            last.QueueLength = qLen;
        }
        else if (forceAppendAtEnd || last.QueueLength != qLen)
        {
            steps.Add(new QueueStepPoint { Time = t, QueueLength = qLen });
        }
    }

    private static double NextUnitUniform(Random rng) => Math.Clamp(rng.NextDouble(), 1e-9, 1.0 - 1e-9);

    private static double SamplePositiveVariate(string? dist, double mean, double sd, double? paramA, double? paramB, double u, Random rng)
    {
        double val = GenerateRandomVariate(dist, mean, sd, paramA, paramB, u, rng);
        return Math.Max(1e-6, val);
    }

    private static ReplicationAggregate ComputeReplicationAggregate(List<ReplicationSummary> reps)
    {
        int n = reps.Count;
        double meanD = reps.Average(r => r.AvgDelayQueue);
        double meanQ = reps.Average(r => r.AvgQueueLength);
        double meanW = reps.Average(r => r.AvgTimeSystem);
        double meanU = reps.Average(r => r.Utilization);

        double sdD = SampleSd(reps.Select(r => r.AvgDelayQueue), meanD);
        double sdQ = SampleSd(reps.Select(r => r.AvgQueueLength), meanQ);
        double sdU = SampleSd(reps.Select(r => r.Utilization), meanU);
        double tCrit = GetTCritical95(n - 1);
        double ciHalf = n > 1 ? tCrit * (sdD / Math.Sqrt(n)) : 0.0;

        return new ReplicationAggregate
        {
            Count = n,
            MeanDelayQueue = Math.Round(meanD, 4),
            SdDelayQueue = Math.Round(sdD, 4),
            CiHalfDelayQueue = Math.Round(ciHalf, 4),
            MeanQueueLength = Math.Round(meanQ, 4),
            SdQueueLength = Math.Round(sdQ, 4),
            MeanTimeSystem = Math.Round(meanW, 4),
            MeanUtilization = Math.Round(meanU, 4),
            SdUtilization = Math.Round(sdU, 4)
        };
    }

    private static double SampleSd(IEnumerable<double> values, double mean)
    {
        var arr = values.ToList();
        if (arr.Count <= 1) return 0.0;
        double sumSq = arr.Sum(v => (v - mean) * (v - mean));
        return Math.Sqrt(sumSq / (arr.Count - 1));
    }

    private static double GetTCritical95(int df)
    {
        if (df <= 0) return 0.0;
        double[] table =
        {
            0, 12.7062, 4.3027, 3.1824, 2.7764, 2.5706, 2.4469, 2.3646, 2.3060, 2.2622, 2.2281,
            2.2010, 2.1788, 2.1604, 2.1448, 2.1314, 2.1199, 2.1098, 2.1009, 2.0930, 2.0860,
            2.0796, 2.0739, 2.0687, 2.0639, 2.0595, 2.0555, 2.0518, 2.0484, 2.0452, 2.0423
        };
        return df < table.Length ? table[df] : 1.96 + (2.4 / df);
    }

    private static double GenerateRandomVariate(string? dist, double mean, double sd, double? paramA, double? paramB, double u, Random rng)
    {
        var d = dist?.Trim().ToLowerInvariant() ?? "exponential";
        switch (d)
        {
            case "uniform":
                double a = paramA ?? Math.Max(0.0, mean - (sd > 0 ? Math.Sqrt(3.0) * sd : mean * 0.5));
                double b = paramB ?? (mean + (sd > 0 ? Math.Sqrt(3.0) * sd : mean * 0.5));
                if (b <= a) b = a + Math.Max(1e-3, mean * 0.1);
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
                double z = SampleStandardNormal(rng);
                double sigma = sd > 0 ? sd : mean * 0.5;
                return Math.Max(mean * 0.01, mean + z * sigma);

            case "exponential":
            default:
                // Inverse transform sampling (Law Sec. 1.4.3 / Prob. 1.8): -mean * ln(1 - U)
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
        public double ServiceTime { get; set; }
        public int Priority { get; set; } = 2;
        public bool HasManualService { get; set; }
    }
}
