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

await DbInitializer.InitializeAsync(app.Services);

app.UseLmsPipeline();
app.MapRazorPages();
app.MapLmsApi();
app.MapScim();

app.Run();

/// <summary>Cho test tích hợp (WebApplicationFactory).</summary>
public partial class Program;
