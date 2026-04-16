using WhatsAppChatbot.Controllers;
using WhatsAppChatbot.Settings;
using MetaChatbot.Services;
using MetaChatbot.Interfaces;
using MongoDB.Driver;
using MetaChatbot.Models;
using AspNetCoreRateLimit;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;

Console.OutputEncoding = System.Text.Encoding.UTF8;
//Console.WriteLine("====== MetaChatbot Login ======");

//User? authenticatedUser = null;

//while (authenticatedUser == null)  // Use authenticatedUser instead of authenticatedCompany
//{
//    Console.Write("Email\\Username: ");
//    var emailOrUsername = Console.ReadLine()?.Trim();

//    Console.Write("Password: ");

//    // Hide password input with asterisks (*)
//    var password = ReadPassword();

//    if (string.IsNullOrWhiteSpace(emailOrUsername) || string.IsNullOrWhiteSpace(password))
//    {
//        Console.WriteLine("Email and password are required.\n");
//        continue;
//    }

//    try
//    {
//        var mongoClient = new MongoClient("mongodb://localhost:27017");
//        var database = mongoClient.GetDatabase("ChatbotDB");
//        var users = database.GetCollection<User>("Users");  // Updated to query the Users collection

//        // Query the Users collection instead of Companies
//        authenticatedUser = await users
//            .Find(u => (u.Email == emailOrUsername || u.Username == emailOrUsername) && u.Password == password)
//            .FirstOrDefaultAsync();

//        if (authenticatedUser == null)
//        {
//            Console.WriteLine("Invalid credentials. Try again.\n");
//        }
//    }
//    catch (Exception ex)
//    {
//        Console.WriteLine($"MongoDB error: {ex.Message}");
//        return;
//    }
//}
//Console.WriteLine($"Welcome, {authenticatedUser.Role} @ {authenticatedUser.CompanyName}!");
//Console.WriteLine("===============================\n");


// Function to read password with masking
static string ReadPassword()
{
    string password = "";
    while (true)
    {
        var key = Console.ReadKey(true);  // true hides the input

        if (key.Key == ConsoleKey.Enter)
        {
            Console.WriteLine();  // Move to the next line after the password is entered
            break;
        }
        else if (key.Key == ConsoleKey.Backspace && password.Length > 0)
        {
            password = password.Substring(0, password.Length - 1);  // Remove last character
            Console.Write("\b \b");  // Remove the asterisk symbol
        }
        else if (!char.IsControl(key.KeyChar))
        {
            password += key.KeyChar;  // Add the character to the password
            Console.Write("*");  // Print an asterisk for each character typed
        }
    }

    return password;
}


var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<ICertificateStore, MongoCertificateStore>();

builder.Services.AddControllersWithViews();

// Set EPPlus license
OfficeOpenXml.ExcelPackage.LicenseContext = OfficeOpenXml.LicenseContext.NonCommercial;

// Load and bind root settings
var rootSettings = new RootSettings();
builder.Configuration.Bind(rootSettings);
builder.Services.AddSingleton(rootSettings);

/// Register HttpClient for use in services
builder.Services.AddHttpClient();

// Register the dynamic model provider factory
builder.Services.AddSingleton<IModelProviderFactory, ModelProviderFactory>();



builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/login";
        options.LogoutPath = "/logout";
    });

builder.Services.AddSession(options =>
{
    options.IdleTimeout = TimeSpan.FromMinutes(5);
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
});


// Optional: Still register OllamaModelProvider if you use local AI in a fixed way somewhere
if (rootSettings.AiComputeLocation?.ToLower() == "local")
{
    builder.Services.AddSingleton<IModelProvider>(sp =>
    {
        var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient();
        return new OllamaModelProvider(
            httpClient,
            rootSettings.LocalAiSettings.Model,
            rootSettings.LocalAiSettings.Url
        );
    });
}

// Add services
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddMemoryCache();
builder.Services.Configure<IpRateLimitOptions>(builder.Configuration.GetSection("IpRateLimiting"));
builder.Services.AddInMemoryRateLimiting();
builder.Services.AddSingleton<IRateLimitConfiguration, RateLimitConfiguration>();
builder.Services.AddSingleton<ProductEmbeddingService>();
builder.Services.AddSingleton<MongoDbService>();
builder.Services.AddSingleton<GoogleCalendarService>();
builder.Services.Configure<RootSettings>(builder.Configuration);



// Register WhatsAppController
builder.Services.AddSingleton<MetaController>(sp =>
    new MetaController(
        sp.GetRequiredService<GoogleCalendarService>(),
        rootSettings,
        sp.GetRequiredService<IModelProviderFactory>(),
        sp.GetRequiredService<IHostApplicationLifetime>(),
        sp.GetRequiredService<IHost>(),
        sp.GetRequiredService<MongoDbService>(),
        sp.GetRequiredService<ProductEmbeddingService>(),
        sp.GetRequiredService<IHttpClientFactory>())
);



// Step 1: Preload certificates asynchronously.
var serviceProvider = builder.Services.BuildServiceProvider();  // Build services container
var certificateStore = serviceProvider.GetRequiredService<ICertificateStore>();
await certificateStore.PreloadCertificatesAsync();  // Preload certificates before Kestrel is configured

// Step 2: Configure Kestrel with certificate loading logic.
builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(80); // HTTP port 80
    options.ListenAnyIP(443, listenOptions =>
    {
        listenOptions.UseHttps(httpsOptions =>
        {
            httpsOptions.ServerCertificateSelector = (connectionContext, domainName) =>
            {
                var certService = serviceProvider.GetRequiredService<ICertificateStore>();
                return certService.GetCertificateForDomain(domainName);
            };
        });
    });
});

// Step 3: Build and run the app.
var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseSession();

// Initialize WhatsAppController and embeddings
using (var scope = app.Services.CreateScope())
{
    var controller = scope.ServiceProvider.GetRequiredService<MetaController>();
    await controller.InitializeAsync();
}

using (var scope = app.Services.CreateScope())
{
    var embeddingService = scope.ServiceProvider.GetRequiredService<ProductEmbeddingService>();
    await embeddingService.InitializeEmbeddingsForAllCompaniesAsync();
}

// Enable Swagger UI in development
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

//app.UseHttpsRedirection();

app.UseSession();          
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");



app.UseStatusCodePagesWithReExecute("/Error/Error404");
app.UseStaticFiles();
app.Use(async (context, next) =>
{
    Console.WriteLine($"Incoming request: {context.Request.Method} {context.Request.Path}");
    await next();
});
app.UseIpRateLimiting();
app.MapControllers();

// Run in console mode if configured
if (rootSettings.RunInConsole?.ToLower() == "true")
{
    await SimulateConsoleChat(app.Services);
}
else
{
    app.Run();  // Start the web API
}

// Console chat logic
static async Task SimulateConsoleChat(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var controller = scope.ServiceProvider.GetRequiredService<MetaController>();

    Console.WriteLine("\nConsole chatbot started. Type 'exit' to quit.\n");

    while (true)
    {
        Console.Write("You: ");
        var input = Console.ReadLine();

        if (string.IsNullOrWhiteSpace(input))
            continue;
        if (input.ToLower() == "exit")
            break;

        await controller.HandleIncomingMessageAsync("ConsoleUser", input, "messenger", "568217559718851");
    }

    Console.WriteLine("Exiting console chatbot mode.");
}
