using Lms.Infrastructure;
using Lms.Infrastructure.Persistence;
using Lms.Web.Api;
using Lms.Web.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddLmsObservability();                        // log có cấu trúc + giám sát
builder.Services.AddLms(builder.Configuration);          // module nghiệp vụ + database + job nền
builder.Services.AddLmsWeb(builder.Configuration, builder.Environment); // đăng nhập, phân quyền, Razor Pages, API
builder.Services.AddLmsLocalization();

var app = builder.Build();

// Lệnh dòng lệnh cho môi trường phát triển (VD tài khoản quản trị nền tảng thử) — chạy xong thì thoát, không khởi động web
if (DevCommands.IsCommand(args)) return await DevCommands.RunAsync(app, args);

await DbInitializer.InitializeAsync(app.Services);

// Lệnh vận hành (xuất/nhập một doanh nghiệp) — chạy sau khi database đã cập nhật, xong thì thoát
if (OpsCommands.IsCommand(args)) return await OpsCommands.RunAsync(app, args);

app.UseLmsPipeline();
app.MapRazorPages();
app.MapLmsApi();
app.MapScim();

app.Run();
return 0;

/// <summary>Cho test tích hợp (WebApplicationFactory).</summary>
public partial class Program;
