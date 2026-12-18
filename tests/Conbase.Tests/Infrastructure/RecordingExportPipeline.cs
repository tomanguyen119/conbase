using System.Collections.Concurrent;
using Conbase.Application.Abstractions;
using Conbase.Application.Security;
using Conbase.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Conbase.Tests.Infrastructure;

/// <summary>One call of the Export Security Pipeline as the test host saw it (Streamed: the file is sent straight from storage, Bytes = its length).</summary>
public sealed record RecordedExport(ExportRequest Request, long UserId, long TenantId, bool Produced, long? Bytes, string? Error, bool Streamed = false);

/// <summary>
/// Test double around whatever IExportSecurityPipeline the application registered (pass-through or the real one): records every call, and
/// refuses every export of the users in <see cref="DeniedUsers"/> before the file is produced (as a policy "Deny Export" would).
/// Tests filter by their own unique entity ids / users, so parallel tests never see each other's calls.
/// </summary>
public sealed class ExportRecorder
{
    private readonly ConcurrentQueue<RecordedExport> _calls = new();
    public ConcurrentDictionary<long, bool> DeniedUsers { get; } = new();
    public IReadOnlyList<RecordedExport> Calls => _calls.ToArray();
    internal void Add(RecordedExport e) => _calls.Enqueue(e);

    public IReadOnlyList<RecordedExport> For(string module, long? entityId = null) =>
        Calls.Where(c => c.Request.Module == module && (entityId is null || c.Request.EntityId == entityId)).ToList();

    /// <summary>Replaces the registered pipeline with this recorder wrapped around it.</summary>
    public static void Decorate(IServiceCollection services, ExportRecorder recorder)
    {
        var inner = services.LastOrDefault(d => d.ServiceType == typeof(IExportSecurityPipeline))
                    ?? throw new InvalidOperationException("IExportSecurityPipeline is not registered.");
        services.RemoveAll<IExportSecurityPipeline>();
        services.AddSingleton(recorder);
        services.AddScoped<IExportSecurityPipeline>(sp => new RecordingExportPipeline(recorder, Create(sp, inner), sp.GetRequiredService<ICurrentUser>()));
    }

    private static IExportSecurityPipeline Create(IServiceProvider sp, ServiceDescriptor d) =>
        d.ImplementationInstance as IExportSecurityPipeline
        ?? (d.ImplementationFactory is not null ? (IExportSecurityPipeline)d.ImplementationFactory(sp)
            : (IExportSecurityPipeline)ActivatorUtilities.CreateInstance(sp, d.ImplementationType!));
}

public sealed class RecordingExportPipeline(ExportRecorder recorder, IExportSecurityPipeline inner, ICurrentUser me) : IExportSecurityPipeline
{
    public async Task<ExportResult> ExportAsync(ExportRequest request, Func<Task<ExportFile>> produce)
    {
        if (recorder.DeniedUsers.ContainsKey(me.UserId))
        {
            recorder.Add(new RecordedExport(request, me.UserId, me.TenantId, false, null, "EXPORT_DENIED"));
            throw new BusinessRuleException("EXPORT_DENIED", "Chính sách xuất tài liệu không cho phép (test).");
        }
        var produced = false;
        try
        {
            var result = await inner.ExportAsync(request, async () =>
            {
                var f = await produce();
                produced = true;
                return f;
            });
            recorder.Add(new RecordedExport(request, me.UserId, me.TenantId, produced, result.File.Length, null, result.File.IsStreamed));
            return result;
        }
        catch (Exception e)
        {
            recorder.Add(new RecordedExport(request, me.UserId, me.TenantId, produced, null, e.GetType().Name));
            throw;
        }
    }
}
