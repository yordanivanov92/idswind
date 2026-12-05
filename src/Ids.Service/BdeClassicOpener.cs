using Ids.Classic;
using Ids.Classic.Bde;
using Ids.Classic.Safety;
using Ids.Core.Mapping;
using Ids.Core.Store;
using Microsoft.Extensions.Logging;

namespace Ids.Service;

/// <summary>The classic tables through BDE: starting check, then a backup before the run's first write.</summary>
public sealed class BdeClassicOpener(string idsRoot, string backupDir) : IClassicOpener
{
    public bool IsProgramRunning() => ClassicProgram.IsRunning();

    public ClassicConnection Open(PriceStore store, IReadOnlyDictionary<string, MappingEntry> mapping, ILogger log)
    {
        var db = new BdeClassicDatabase(idsRoot);
        try
        {
            var (sink, problems) = ClassicSession.Open(db, idsRoot, backupDir, store, mapping, log);
            return new ClassicConnection(sink, problems, db);
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }
}
