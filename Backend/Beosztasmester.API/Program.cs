using Beosztasmester.Exceptions;
using Beosztasmester.Middleware;
using Beosztasmester.Models;
using Beosztasmester.Services;
using Beosztasmester.Services.RuleCatalog;
using Microsoft.EntityFrameworkCore;

namespace Beosztasmester;

public partial class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Services.AddControllers();
        builder.Services.AddProblemDetails();

        builder.Services.AddScoped<IEmployeeService, EmployeeService>();
        builder.Services.AddScoped<IMasterDataService, MasterDataService>();
        builder.Services.AddScoped<IRulesService, RulesService>();
        builder.Services.AddSingleton<IRuleTypeDefinition, CoverageRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, OneShiftPerDayRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, MinimumRestRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, CompetencyRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, UnavailabilityRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, MaximumHoursRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, MaximumConsecutiveWorkDaysRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, MaximumConsecutiveNightsRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, MinimumDaysOffRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, RequestsRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, WorkloadEvennessRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, FairNightDistributionRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, FairWeekendDistributionRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, PatternStabilityRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, OverCoverageRule>();
        builder.Services.AddSingleton<IRuleTypeDefinition, PreviousVersionDeviationRule>();
        builder.Services.AddSingleton<RuleTypeRegistry>();
        builder.Services.AddSingleton<IRosterValidator, RosterValidator>();

        builder.Services.AddScoped<IRequestsService, RequestsService>();
        builder.Services.AddScoped<IUnavailabilitiesService, UnavailabilitiesService>();

        builder.Services.AddScoped<IIntegrationService, IntegrationService>();
        builder.Services.AddScoped<IAuditService, AuditService>();

        builder.Services.AddScoped<IDemandsService, DemandsService>();
        builder.Services.AddScoped<IRostersService, RostersService>();
        builder.Services.AddSingleton<TrafficLogWriter>();
        builder.Services.AddTransient<SolverTrafficLoggingHandler>();

        builder.Services.AddDbContext<DataContext>(options =>
            options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

        builder.Services.AddHttpClient<IHorizonsService, HorizonsService>(client =>
        {
            var solverUrl = builder.Configuration["SolverService:BaseUrl"] ?? "http://solver:8000";
            client.BaseAddress = new Uri(solverUrl);
        }).AddHttpMessageHandler<SolverTrafficLoggingHandler>();

        builder.Services.AddOpenApi();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();

        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

        var app = builder.Build();

        app.UseMiddleware<TrafficLoggingMiddleware>();
        app.UseExceptionHandler(_ => { });

        if (app.Environment.IsDevelopment())
        {
            await using var scope = app.Services.CreateAsyncScope();
            var dataContext = scope.ServiceProvider.GetRequiredService<DataContext>();
            await DatabaseSeeder.SeedAsync(dataContext);
        }

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var horizonsService = scope.ServiceProvider.GetRequiredService<IHorizonsService>();
            await horizonsService.RecoverInterruptedRunsAsync(CancellationToken.None);
        }

        app.UseExceptionHandler();

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi();
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseHttpsRedirection();
        app.UseAuthorization();
        app.MapControllers();
        app.Run();
    }
}
