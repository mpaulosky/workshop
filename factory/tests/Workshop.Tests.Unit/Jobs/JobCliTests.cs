using Workshop.Config;
using Workshop.Jobs;

namespace Workshop.Tests.Unit.Jobs;

public sealed class JobCliTests : IDisposable
{
	private static readonly WorkshopConfig s_config = new(
		1, 3, new WorkshopLabels("workshop", "workshop:needs-info", "workshop:needs-human"), []);

	private readonly TempDirectory _folder = new();
	private readonly StringWriter _output = new();
	private readonly StringWriter _error = new();
	private readonly JobStore _store;
	private readonly JobCli _cli;

	public JobCliTests()
	{
		_store = new JobStore(_folder.Path);
		_cli = new JobCli(_store, s_config, new FixedTime(FixedTime.Noon), _output, _error);
	}

	public void Dispose()
	{
		_output.Dispose();
		_error.Dispose();
		_folder.Dispose();
	}

	[Fact]
	public void Run_New_SavesAJobAtIntake()
	{
		// Arrange

		// Act
		int exitCode = _cli.Run(["new", "42", "Add User search"]);

		// Assert
		exitCode.Should().Be(0);
		_store.Load(42).Value.Should().BeEquivalentTo(new { Title = "Add User search", Stage = JobStage.Intake });
	}

	[Fact]
	public void Run_NewForAnExistingJob_IsRefused()
	{
		// Arrange
		_cli.Run(["new", "42", "Add User search"]);

		// Act
		int exitCode = _cli.Run(["new", "42", "Again"]);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Job.AlreadyExists");
	}

	[Fact]
	public void Run_MoveLegal_SavesTheMoveWithItsNote()
	{
		// Arrange
		_cli.Run(["new", "42", "Add User search"]);

		// Act
		int exitCode = _cli.Run(["move", "42", "spec", "--note", "accepted"]);

		// Assert
		exitCode.Should().Be(0);
		_store.Load(42).Value.Should().BeEquivalentTo(new
		{
			Stage = JobStage.Spec,
			History = new[] { new JobEvent(JobStage.Intake, JobStage.Spec, FixedTime.Noon, "accepted") },
		});
	}

	[Theory]
	[InlineData("build", "Job.IllegalMove")]
	[InlineData("nowhere", "Job.UnknownStage")]
	public void Run_MoveRefused_LeavesTheJobAsItWas(string stage, string errorCode)
	{
		// Arrange
		_cli.Run(["new", "42", "Add User search"]);

		// Act
		int exitCode = _cli.Run(["move", "42", stage]);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain(errorCode);
		_store.Load(42).Value.Should().BeEquivalentTo(new { Stage = JobStage.Intake });
	}

	[Fact]
	public void Run_MoveUnknownJob_FailsWithJobNotFound()
	{
		// Arrange

		// Act
		int exitCode = _cli.Run(["move", "7", "spec"]);

		// Assert
		exitCode.Should().Be(1);
		_error.ToString().Should().Contain("Job.NotFound");
	}

	[Fact]
	public void Run_List_PrintsOneLinePerJob()
	{
		// Arrange
		_cli.Run(["new", "42", "Add User search"]);
		_cli.Run(["new", "7", "Fix sign-out"]);

		// Act
		int exitCode = _cli.Run(["list"]);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Be($"7\tIntake\t0\tFix sign-out{Environment.NewLine}42\tIntake\t0\tAdd User search{Environment.NewLine}");
	}

	[Fact]
	public void Run_Show_PrintsTheJobAsJson()
	{
		// Arrange
		_cli.Run(["new", "42", "Add User search"]);

		// Act
		int exitCode = _cli.Run(["show", "42"]);

		// Assert
		exitCode.Should().Be(0);
		_output.ToString().Should().Contain("\"title\": \"Add User search\"");
	}

	[Theory]
	[InlineData()]
	[InlineData("fly")]
	[InlineData("new", "x", "Title")]
	[InlineData("move", "42")]
	public void Run_BadArguments_PrintsUsageAndExitsTwo(params string[] args)
	{
		// Arrange

		// Act
		int exitCode = _cli.Run(args);

		// Assert
		exitCode.Should().Be(2);
		_error.ToString().Should().Contain("usage: job");
	}
}
