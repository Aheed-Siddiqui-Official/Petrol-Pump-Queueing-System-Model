using System.Text.Json.Serialization;

namespace PetrolQueueCalculator.Models;

public class DistributionInput
{
    public string DistType { get; set; } = "Exponential"; // Exponential, Uniform, Gamma, Deterministic, Empirical
    public string Unit { get; set; } = "seconds";
    public string Type { get; set; } = "time"; // "time" or "rate"
    public double? Value { get; set; } // Mean time or rate
    public double? Sd { get; set; } // Standard deviation
    public double? ParamA { get; set; } // Min (Uniform), Shape k (Gamma), Constant (Deterministic)
    public double? ParamB { get; set; } // Max (Uniform), Scale theta (Gamma)
}

public class QueueCalcRequest
{
    public string Model { get; set; } = "MM1"; // MM1, MMc, MG1, MGc, GG1, GGc
    public int Servers { get; set; } = 1;
    public string DisplayUnit { get; set; } = "minutes";
    public DistributionInput? Arrival { get; set; }
    public DistributionInput? Service { get; set; }
}

public class QueueMetricItem
{
    [JsonPropertyName("key")]
    public string Key { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("value")]
    public double Value { get; set; }

    [JsonPropertyName("unit")]
    public string Unit { get; set; } = string.Empty;
}

public class QueueCalcResponse
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = string.Empty;

    [JsonPropertyName("servers")]
    public int Servers { get; set; } = 1;

    [JsonPropertyName("isStable")]
    public bool IsStable { get; set; } = true;

    [JsonPropertyName("results")]
    public List<QueueMetricItem> Results { get; set; } = new();

    [JsonPropertyName("steps")]
    public List<string> Steps { get; set; } = new();

    [JsonPropertyName("warning")]
    public string? Warning { get; set; }
}

public class ManualCustomerInput
{
    public int Id { get; set; }
    public double ArrivalTime { get; set; }
    public double ServiceTime { get; set; }
    public int Priority { get; set; } = 2; // 1: High, 2: Normal, 3: Low
}

public class SimulationRequest
{
    public string Model { get; set; } = "MM1"; // MM1, MMc, MG1, MGc, GG1, GGc
    public int Servers { get; set; } = 1;
    public int CustomerCount { get; set; } = 10;
    public string TimeUnit { get; set; } = "seconds";
    public string PriorityMode { get; set; } = "None"; // "None" (FCFS) or "Priority"
    public string StoppingRule { get; set; } = "CustomersCompleted"; // CustomersCompleted, DelaysCompleted (Law 1.4.1), FixedTime (Law 1.4.6)
    public double? TimeEnd { get; set; } // Fixed simulation horizon T_end (when StoppingRule = FixedTime)
    public string FirstArrivalMode { get; set; } = "AfterFirstInterArrival"; // AfterFirstInterArrival (t1=A1, Law 1.4) or AtZero (t1=0)
    public string ServerSelectionRule { get; set; } = "LowestId"; // LowestId (Law Prob 1.19) or Random (Law Prob 1.20)
    public int Replications { get; set; } = 1; // Independent replications R >= 1 (Law 1.4.5 / Prob 1.9)
    public double? DelayThreshold { get; set; } // Optional threshold tau for P(D_i > tau) (Law Prob 1.7f)
    public int? Seed { get; set; }
    public DistributionInput? Arrival { get; set; }
    public DistributionInput? Service { get; set; }
    public List<ManualCustomerInput>? ManualCustomers { get; set; }
}

public class SimulationTraceRow
{
    [JsonPropertyName("customerId")]
    public int CustomerId { get; set; }

    [JsonPropertyName("randomArrival")]
    public double? RandomArrival { get; set; }

    [JsonPropertyName("interArrivalTime")]
    public double InterArrivalTime { get; set; }

    [JsonPropertyName("arrivalTime")]
    public double ArrivalTime { get; set; }

    [JsonPropertyName("randomService")]
    public double? RandomService { get; set; }

    [JsonPropertyName("serviceTime")]
    public double ServiceTime { get; set; }

    [JsonPropertyName("priority")]
    public int Priority { get; set; } = 2; // 1: High, 2: Normal, 3: Low

    [JsonPropertyName("priorityName")]
    public string PriorityName { get; set; } = "Normal";

    [JsonPropertyName("assignedServer")]
    public int AssignedServer { get; set; } = 1;

    [JsonPropertyName("serviceStartTime")]
    public double ServiceStartTime { get; set; }

    [JsonPropertyName("serviceEndTime")]
    public double ServiceEndTime { get; set; }

    [JsonPropertyName("waitInQueue")]
    public double WaitInQueue { get; set; } // ServiceStartTime - ArrivalTime

    [JsonPropertyName("timeInSystem")]
    public double TimeInSystem { get; set; } // ServiceEndTime - ArrivalTime = WaitInQueue + ServiceTime

    [JsonPropertyName("serverIdleTime")]
    public double ServerIdleTime { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "Completed"; // Completed, In Service, In Queue
}

public class ReplicationSummary
{
    [JsonPropertyName("replication")]
    public int Replication { get; set; }

    [JsonPropertyName("customersDelayed")]
    public int CustomersDelayed { get; set; }

    [JsonPropertyName("totalTime")]
    public double TotalTime { get; set; }

    [JsonPropertyName("avgDelayQueue")]
    public double AvgDelayQueue { get; set; }

    [JsonPropertyName("avgQueueLength")]
    public double AvgQueueLength { get; set; }

    [JsonPropertyName("avgTimeSystem")]
    public double AvgTimeSystem { get; set; }

    [JsonPropertyName("utilization")]
    public double Utilization { get; set; }
}

public class ReplicationAggregate
{
    [JsonPropertyName("count")]
    public int Count { get; set; }

    [JsonPropertyName("meanDelayQueue")]
    public double MeanDelayQueue { get; set; }

    [JsonPropertyName("sdDelayQueue")]
    public double SdDelayQueue { get; set; }

    [JsonPropertyName("ciHalfDelayQueue")]
    public double CiHalfDelayQueue { get; set; }

    [JsonPropertyName("meanQueueLength")]
    public double MeanQueueLength { get; set; }

    [JsonPropertyName("sdQueueLength")]
    public double SdQueueLength { get; set; }

    [JsonPropertyName("meanTimeSystem")]
    public double MeanTimeSystem { get; set; }

    [JsonPropertyName("meanUtilization")]
    public double MeanUtilization { get; set; }

    [JsonPropertyName("sdUtilization")]
    public double SdUtilization { get; set; }
}

public class QueueStepPoint
{
    [JsonPropertyName("time")]
    public double Time { get; set; }

    [JsonPropertyName("queueLength")]
    public int QueueLength { get; set; }
}

public class ServerStat
{
    [JsonPropertyName("serverId")]
    public int ServerId { get; set; }

    [JsonPropertyName("busyTime")]
    public double BusyTime { get; set; }

    [JsonPropertyName("idleTime")]
    public double IdleTime { get; set; }

    [JsonPropertyName("utilization")]
    public double Utilization { get; set; }

    [JsonPropertyName("customersServed")]
    public int CustomersServed { get; set; }
}

public class PriorityStat
{
    [JsonPropertyName("priority")]
    public int Priority { get; set; }

    [JsonPropertyName("priorityName")]
    public string PriorityName { get; set; } = string.Empty;

    [JsonPropertyName("count")]
    public int Count { get; set; }

    [JsonPropertyName("avgWaitQueue")]
    public double AvgWaitQueue { get; set; }

    [JsonPropertyName("avgTimeSystem")]
    public double AvgTimeSystem { get; set; }
}

public class SimulationResponse
{
    [JsonPropertyName("model")]
    public string Model { get; set; } = "MM1";

    [JsonPropertyName("servers")]
    public int Servers { get; set; } = 1;

    [JsonPropertyName("customerCount")]
    public int CustomerCount { get; set; }

    [JsonPropertyName("timeUnit")]
    public string TimeUnit { get; set; } = "seconds";

    [JsonPropertyName("priorityMode")]
    public string PriorityMode { get; set; } = "None";

    [JsonPropertyName("stoppingRule")]
    public string StoppingRule { get; set; } = "CustomersCompleted";

    [JsonPropertyName("firstArrivalMode")]
    public string FirstArrivalMode { get; set; } = "AfterFirstInterArrival";

    [JsonPropertyName("serverSelectionRule")]
    public string ServerSelectionRule { get; set; } = "LowestId";

    [JsonPropertyName("replications")]
    public int Replications { get; set; } = 1;

    [JsonPropertyName("totalSimulationTime")]
    public double TotalSimulationTime { get; set; }

    [JsonPropertyName("simulatedUtilization")]
    public double SimulatedUtilization { get; set; }

    [JsonPropertyName("serverStats")]
    public List<ServerStat> ServerStats { get; set; } = new();

    [JsonPropertyName("avgWaitQueue")]
    public double AvgWaitQueue { get; set; } // d_hat(n)

    [JsonPropertyName("avgTimeSystem")]
    public double AvgTimeSystem { get; set; } // w_hat(n)

    [JsonPropertyName("indirectAvgTimeSystem")]
    public double? IndirectAvgTimeSystem { get; set; } // w_tilde = d_hat + E(S) (Law Eq. 1.7)

    [JsonPropertyName("avgQueueLength")]
    public double AvgQueueLength { get; set; } // q_hat(n) = Area Q(t) / T

    [JsonPropertyName("avgNumberSystem")]
    public double AvgNumberSystem { get; set; } // l_hat(n) = Area L(t) / T

    [JsonPropertyName("avgInterArrivalTime")]
    public double AvgInterArrivalTime { get; set; }

    [JsonPropertyName("avgServiceTime")]
    public double AvgServiceTime { get; set; }

    [JsonPropertyName("maxWaitTime")]
    public double MaxWaitTime { get; set; }

    [JsonPropertyName("maxTimeSystem")]
    public double MaxTimeSystem { get; set; } // Law Prob 1.7e

    [JsonPropertyName("maxQueueLength")]
    public int MaxQueueLength { get; set; }

    [JsonPropertyName("throughput")]
    public double Throughput { get; set; }

    [JsonPropertyName("customersWaitedCount")]
    public int CustomersWaitedCount { get; set; }

    [JsonPropertyName("customersWaitedPercent")]
    public double CustomersWaitedPercent { get; set; }

    [JsonPropertyName("numCustsDelayed")]
    public int NumCustsDelayed { get; set; }

    [JsonPropertyName("customersArrived")]
    public int CustomersArrived { get; set; }

    [JsonPropertyName("remainingInQueue")]
    public int RemainingInQueue { get; set; }

    [JsonPropertyName("remainingInService")]
    public int RemainingInService { get; set; }

    [JsonPropertyName("delayThreshold")]
    public double DelayThreshold { get; set; }

    [JsonPropertyName("excessDelayProportion")]
    public double ExcessDelayProportion { get; set; } // P(D_i > threshold), Law Prob 1.7f

    [JsonPropertyName("priorityStats")]
    public List<PriorityStat> PriorityStats { get; set; } = new();

    [JsonPropertyName("replicationResults")]
    public List<ReplicationSummary> ReplicationResults { get; set; } = new();

    [JsonPropertyName("replicationStats")]
    public ReplicationAggregate? ReplicationStats { get; set; }

    [JsonPropertyName("queueStepHistory")]
    public List<QueueStepPoint> QueueStepHistory { get; set; } = new();

    [JsonPropertyName("rows")]
    public List<SimulationTraceRow> Rows { get; set; } = new();

    // Theoretical Comparison
    [JsonPropertyName("theoreticalRho")]
    public double? TheoreticalRho { get; set; }

    [JsonPropertyName("isTheoreticalStable")]
    public bool IsTheoreticalStable { get; set; }

    [JsonPropertyName("theoreticalLq")]
    public double? TheoreticalLq { get; set; }

    [JsonPropertyName("theoreticalWq")]
    public double? TheoreticalWq { get; set; }

    [JsonPropertyName("theoreticalL")]
    public double? TheoreticalL { get; set; }

    [JsonPropertyName("theoreticalW")]
    public double? TheoreticalW { get; set; }

    [JsonPropertyName("theoreticalP0")]
    public double? TheoreticalP0 { get; set; }
}

public class PetrolDataPreset
{
    [JsonPropertyName("vehicles")]
    public int Vehicles { get; set; } = 300;

    [JsonPropertyName("days")]
    public int Days { get; set; } = 6;

    [JsonPropertyName("interArrival")]
    public DistributionMetric InterArrival { get; set; } = new(40.146259, 23.537981);

    [JsonPropertyName("service")]
    public DistributionMetric Service { get; set; } = new(39.943333, 23.451796);

    [JsonPropertyName("chiSquareTest")]
    public ChiSquareSummary ChiSquareTest { get; set; } = new();
}

public class DistributionMetric
{
    [JsonPropertyName("meanSec")]
    public double MeanSec { get; set; }

    [JsonPropertyName("sdSec")]
    public double SdSec { get; set; }

    public DistributionMetric(double meanSec, double sdSec)
    {
        MeanSec = meanSec;
        SdSec = sdSec;
    }
}

public class ChiSquareSummary
{
    [JsonPropertyName("distributionTested")]
    public string DistributionTested { get; set; } = "Poisson";

    [JsonPropertyName("intervals")]
    public int Intervals { get; set; } = 37;

    [JsonPropertyName("intervalMinutes")]
    public int IntervalMinutes { get; set; } = 5;

    [JsonPropertyName("lambdaEstimated")]
    public double LambdaEstimated { get; set; } = 7.5405;

    [JsonPropertyName("sampleVariance")]
    public double SampleVariance { get; set; } = 2.0886;

    [JsonPropertyName("chiSquareCalculated")]
    public double ChiSquareCalculated { get; set; } = 19.5265;

    [JsonPropertyName("chiSquareCritical")]
    public double ChiSquareCritical { get; set; } = 9.4877;

    [JsonPropertyName("degreesOfFreedom")]
    public int DegreesOfFreedom { get; set; } = 4;

    [JsonPropertyName("pValue")]
    public double PValue { get; set; } = 0.000619;

    [JsonPropertyName("decision")]
    public string Decision { get; set; } = "Reject H0 (Poisson Rejected)";

    [JsonPropertyName("bestFitModel")]
    public string BestFitModel { get; set; } = "G/G/1";
}

public class ErrorResponse
{
    [JsonPropertyName("error")]
    public string Error { get; set; } = string.Empty;
}
