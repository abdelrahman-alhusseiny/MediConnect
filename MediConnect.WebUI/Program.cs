using MediConnect.DataAccess;
using MediConnect.DataAccess.Data.Seeders;
using MediConnect.DataAccess.Repository;
using MediConnect.DataAccess.Repository.IRepository;
using MediConnect.Models.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Stripe;

namespace MediConnect.WebUI
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // =====================================================
            // MVC + API
            // =====================================================
            builder.Services.AddControllersWithViews();

            // =====================================================
            // Database
            // =====================================================
            builder.Services.AddDbContext<ApplicationDbContext>(options =>
                options.UseSqlServer(
                    builder.Configuration.GetConnectionString("DefaultConnection")));

            // =====================================================
            // Identity
            // =====================================================
            builder.Services
                .AddIdentity<ApplicationUser, IdentityRole>()
                .AddEntityFrameworkStores<ApplicationDbContext>()
                .AddDefaultTokenProviders();

            // =====================================================
            // Identity Options
            // =====================================================
            builder.Services.Configure<IdentityOptions>(options =>
            {
                // Password
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Password.RequiredLength = 8;
                options.Password.RequiredUniqueChars = 3;

                // Lockout
                options.Lockout.DefaultLockoutTimeSpan =
                    TimeSpan.FromMinutes(5);

                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.AllowedForNewUsers = true;

                // User
                options.User.RequireUniqueEmail = true;
            });

            // =====================================================
            // Cookie Authentication
            // =====================================================
            builder.Services.ConfigureApplicationCookie(options =>
            {
                options.Cookie.Name = "SecureAppCookie";
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.None;
                options.Cookie.SameSite = SameSiteMode.Lax;

                options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
                options.SlidingExpiration = true;

                options.Events.OnRedirectToLogin = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                    {
                        context.Response.StatusCode =
                            StatusCodes.Status401Unauthorized;

                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                };

                options.Events.OnRedirectToAccessDenied = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                    {
                        context.Response.StatusCode =
                            StatusCodes.Status403Forbidden;

                        return Task.CompletedTask;
                    }

                    context.Response.Redirect(context.RedirectUri);
                    return Task.CompletedTask;
                };
            });

            // =====================================================
            // Unit Of Work
            // =====================================================
            builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

            // =====================================================
            // Stripe
            // =====================================================
            StripeConfiguration.ApiKey =
                builder.Configuration["Stripe:SecretKey"];

            // =====================================================
            // Swagger
            // =====================================================
            builder.Services.AddEndpointsApiExplorer();

            builder.Services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo
                {
                    Title = "MediConnect API",
                    Version = "v1",
                    Description = "API endpoints for MediConnect"
                });
            });

            // =====================================================
            // CORS
            // =====================================================
            builder.Services.AddCors(options =>
            {
                options.AddPolicy("AllowFrontend", policy =>
                {
                    policy
                        .WithOrigins("http://localhost:5173")
                        .AllowAnyHeader()
                        .AllowAnyMethod()
                        .AllowCredentials();
                });
            });

            // =====================================================
            // Stripe Configuration
            // =====================================================

            StripeConfiguration.ApiKey = builder.Configuration["Stripe:SecretKey"];

            var app = builder.Build();

            // =====================================================
            // Seed Roles & Users
            // =====================================================
            using (var scope = app.Services.CreateScope())
            {
                var services = scope.ServiceProvider;

                var userManager =
                    services.GetRequiredService<UserManager<ApplicationUser>>();

                var roleManager =
                    services.GetRequiredService<RoleManager<IdentityRole>>();

                await IdentitySeeder.SeedAsync(
                    userManager,
                    roleManager);
            }

            // =====================================================
            // Middleware
            // =====================================================
            if (!app.Environment.IsDevelopment())
            {
                app.UseHsts();
            }

            app.UseHttpsRedirection();

            app.UseStaticFiles();

            app.UseRouting();

            app.UseCors("AllowFrontend");

            app.UseAuthentication();

            app.UseAuthorization();

            // =====================================================
            // Swagger
            // =====================================================
            app.UseSwagger();

            app.UseSwaggerUI(options =>
            {
                options.SwaggerEndpoint(
                    "/swagger/v1/swagger.json",
                    "MediConnect API v1");

                options.RoutePrefix = "swagger";
            });

            // =====================================================
            // MVC Routes
            // =====================================================
            app.MapControllerRoute(
                name: "areas",
                pattern:
                "{area:exists}/{controller=Home}/{action=Index}/{id?}");

            app.MapControllerRoute(
                name: "default",
                pattern:
                "{controller=Home}/{action=Index}/{id?}");

            // =====================================================
            // API Routes
            // =====================================================
            app.MapControllers();

            //app.MapGet("/", () => Results.Redirect("/swagger"));

            app.Run();
        }
    }
}
