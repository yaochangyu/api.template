using JobBank1111.Infrastructure;

namespace JobBank1111.Job.Test;

public class EnvironmentUtilityTests
{
    [Fact]
    public void ReadEnvironmentFile_DoesNotOverwriteExistingEnvironmentVariable()
    {
        var keyExisting = $"TPL_TEST_EXISTING_{Guid.NewGuid():N}";
        var keyNew = $"TPL_TEST_NEW_{Guid.NewGuid():N}";
        var tempDir = Directory.CreateTempSubdirectory("env-test-");

        try
        {
            Environment.SetEnvironmentVariable(keyExisting, "from-shell");
            Environment.SetEnvironmentVariable(keyNew, null);

            File.WriteAllLines(
                Path.Combine(tempDir.FullName, "local.env"),
                [
                    "# comment",
                    $"{keyExisting}=from-file",
                    $"{keyNew}=from-file-new=with-equals"
                ]);

            EnvironmentUtility.ReadEnvironmentFile(tempDir.FullName, "local.env");

            Assert.Equal("from-shell", Environment.GetEnvironmentVariable(keyExisting));
            Assert.Equal("from-file-new=with-equals", Environment.GetEnvironmentVariable(keyNew));
        }
        finally
        {
            Environment.SetEnvironmentVariable(keyExisting, null);
            Environment.SetEnvironmentVariable(keyNew, null);
            tempDir.Delete(recursive: true);
        }
    }
}
