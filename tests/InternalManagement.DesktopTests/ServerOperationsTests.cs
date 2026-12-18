using System.IO;
using System.Text.Json.Nodes;
using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public sealed class ServerOperationsTests
{
    [Theory]
    [InlineData("Authorization: Bearer sensitive")]
    [InlineData("password=sensitive")]
    [InlineData("postgresql://user:sensitive@private-host/db")]
    [InlineData("GET /?id=sensitive")]
    [InlineData("email sensitive@example.com")]
    public void RedactsSensitiveLines(string line) =>
        Assert.DoesNotContain("sensitive",RailwayReader.Mask(line));

    [Fact]
    public void HttpLogStripsParametersAndClassifiesFailures()
    {
        var log=RailwayReader.ParseLog(new JsonObject { ["httpStatus"]=503,["method"]="GET",
            ["path"]="/api/classes/999?token=private", ["totalDuration"]=65 });
        Assert.Equal("ERROR",log.Level);
        Assert.Contains("/api/classes/:id",log.Text);
        Assert.DoesNotContain("private",log.Text);
        Assert.DoesNotContain("999",log.Text);
    }

    [Fact]
    public void BackupFoldersSeparateEnvironments()
    {
        var prod=new DatabaseKey(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
        var staging=prod with { Environment=Guid.NewGuid() };
        Assert.NotEqual(prod.Folder,staging.Folder);
        Assert.StartsWith(PostgresArchive.Root,prod.Folder);
    }

    [Fact]
    public async Task RejectsBadChecksumBeforeRunningPostgres()
    {
        var path=Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path+".sha256","invalid");
            await Assert.ThrowsAsync<InvalidDataException>(()=>PostgresArchive.Verify(path,default));
        }
        finally { File.Delete(path); File.Delete(path+".sha256"); }
    }
}
