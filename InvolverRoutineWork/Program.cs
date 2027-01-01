using System;

using DataAccess.Data;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults()
    .ConfigureServices(services =>
    {
        var connectionString = Environment.GetEnvironmentVariable("sqldb_connection");
        services.AddDbContext<ApplicationDbContext>(options =>
            options.UseSqlServer(
                connectionString,
                // Azure SQL 維護或切換節點時會短暫斷線。自己開的交易要包在 CreateExecutionStrategy 裡，否則會丟例外
                // -1 與 0 是執行中連線被切斷（傳輸層錯誤、連線無法復原），EF Core 預設不重試；
                // 排程的每個操作都可以安全重做，所以一起重試。指令逾時（-2）不重試
                sqlServer => sqlServer.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: [-1, 0])));
        services.AddLogging(); // 註冊ILogger
    })
    .Build();

host.Run();