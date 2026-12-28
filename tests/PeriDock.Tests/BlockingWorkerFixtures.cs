namespace PeriDock.Tests;

// These fixtures deliberately hold a worker while another operation must progress.
// Do not let unrelated fixtures exhaust a small pool before the rendezvous begins.
// Operations inside each test still race with the original deadlines.
[CollectionDefinition(nameof(BlockingWorkerFixtures), DisableParallelization = true)]
public sealed class BlockingWorkerFixtures { }
