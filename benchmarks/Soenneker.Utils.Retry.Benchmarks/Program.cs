using BenchmarkDotNet.Running;
using Soenneker.Utils.Retry.Benchmarks;

BenchmarkSwitcher.FromTypes([typeof(RetryBenchmarks)]).Run(["--inProcess", .. args]);
