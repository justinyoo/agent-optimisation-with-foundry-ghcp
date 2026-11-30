using ContosoTravel.Scripts;
using Xunit;

namespace ContosoTravel.Tests.Scripts;

public class FineTuneJobsTests
{
    [Fact]
    public void StatusAndJobId_ReadAzdOutputLikeTheSedAndJqCalls()
    {
        var show = """
            Environment configured. Fetching job...
            { not json, just a log line
              {
              "job": {"status": null, "hyperparameters": {"status": false}},
              "events": [{"status": "Running"}],
              "result": {"status": "Succeeded"}
            }
            """;
        var list = """
            [
              {"id": "ftjob-old", "suffix": "contoso-student-v1-old"},
              {"data": [{"suffix": 7, "id": "ftjob-number"}, {"suffix": "contoso-student-v1", "id": null, "jobId": "ftjob-new"}]}
            ]
            """;

        var document = FineTuneJobs.ParseOutput(show);

        Assert.Equal("running", FineTuneJobs.Status(document));
        Assert.Equal("ftjob-new", FineTuneJobs.JobId(FineTuneJobs.ParseOutput(list), "contoso-student-v1"));
        Assert.Null(FineTuneJobs.JobId(FineTuneJobs.ParseOutput(list), "7"));
        Assert.Null(FineTuneJobs.ParseOutput("ERROR: job not found"));
    }
}
