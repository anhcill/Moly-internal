using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public sealed class ServerControlTests
{
    private static ControlSnapshot State()
    {
        var service=new ServiceStat("ac75b4cd-3092-4f04-8924-89f931d40482","test",
            Guid.NewGuid().ToString(),"staging",Guid.NewGuid().ToString(),"internal-management-api",
            "SUCCESS","test",null,null,null,null,null,null,null,null,null,null,null,null);
        var current=new DeployInfo(Guid.NewGuid().ToString(),DateTime.Now,"SUCCESS","main","aaaaaaaa","current")
            { FullCommit=new string('a',40),Repository="test/repo" };
        var prior=current with {Id=Guid.NewGuid().ToString(),Time=current.Time.AddDays(-1),State="REMOVED",
            Commit="bbbbbbbb",FullCommit=new string('b',40)};
        return new(service,[current,prior],"0");
    }

    [Theory]
    [InlineData("Restart","restart")]
    [InlineData("Redeploy","redeploy")]
    [InlineData("MaintenanceOn","variable")]
    [InlineData("MaintenanceOff","variable")]
    [InlineData("Rollback","redeploy")]
    public void CommandsPinAllIdsAndOnlyRollbackSetsCommit(string action,string verb)
    {
        var state=State() with {Maintenance=action=="MaintenanceOff"?"1":"0"};
        var plan=ServerControl.Plan(state,Enum.Parse<ServerAction>(action),state.Deploys[1]);
        var args=plan.Arguments();
        Assert.Equal(verb,args[0]);
        Assert.Equal(state.Service.ProjectId,args[Array.IndexOf(args,"-p")+1]);
        Assert.Equal(state.Service.EnvId,args[Array.IndexOf(args,"-e")+1]);
        Assert.Equal(state.Service.Id,args[Array.IndexOf(args,"-s")+1]);
        Assert.DoesNotContain("--from-source",args);
        Assert.Equal(action=="Rollback",args.Contains("--commit"));
        if(action=="Rollback") Assert.Contains(state.Deploys[1].FullCommit,args);
        if(verb=="variable") Assert.Contains("MOLY_MAINTENANCE_MODE="+(action=="MaintenanceOn"?"1":"0"),args);
        ServerControl.Validate(plan,state,plan.Phrase,true);
    }

    [Fact]
    public void RefusesStaleOrUnconfirmedRequests()
    {
        var s=State();
        var p=ServerControl.Plan(s,ServerAction.Restart);
        Assert.Throws<UnauthorizedAccessException>(()=>ServerControl.Validate(p,s,p.Phrase,false));
        Assert.Throws<UnauthorizedAccessException>(()=>ServerControl.Validate(p,s,"",true));
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Validate(p with {Created=p.Created.AddMinutes(-5)},s,p.Phrase,true));
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Validate(p,s with {Maintenance="1"},p.Phrase,true));
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Validate(p,s with {Service=s.Service with {Env="production"}},p.Phrase,true));
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Validate(p,s with {Deploys=[s.Latest with {Id=Guid.NewGuid().ToString()}]},p.Phrase,true));
    }

    [Fact]
    public void RejectsUnsafeRollbackAndUnsupportedMaintenance()
    {
        var s=State();
        var db=s with {Service=s.Service with {Name="Postgres"}};
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Plan(db,ServerAction.MaintenanceOn));
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Plan(db,ServerAction.Redeploy));
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Plan(s,ServerAction.MaintenanceOff));
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Plan(s,ServerAction.Rollback,s.Latest));
        Assert.Throws<InvalidOperationException>(()=>ServerControl.Plan(s,ServerAction.Rollback,State().Deploys[1]));
        var old=s.Deploys[1];
        foreach(var invalid in new[] {old with {State="FAILED"}, old with {FullCommit="--yes"},old with {Repository="other/repo"}})
            Assert.Empty((s with { Deploys=[s.Latest,invalid] }).Candidates);
    }
}
