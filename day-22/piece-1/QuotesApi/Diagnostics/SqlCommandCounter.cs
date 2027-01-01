using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace QuotesApi.Diagnostics;

//Counts every SQL command EF Core sends, from any endpoint or background service.
//Dapper queries do not go through EF Core and are not counted.
public sealed class SqlCommandCounter : DbCommandInterceptor
{
    public static readonly SqlCommandCounter Instance = new();

    private long _count;

    public long Count => Interlocked.Read(ref _count);

    //Called once for each command, whichever way it is then executed
    public override DbCommand CommandInitialized(CommandEndEventData eventData, DbCommand result)
    {
        Interlocked.Increment(ref _count);
        return result;
    }
}
