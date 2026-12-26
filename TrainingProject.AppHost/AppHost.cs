var builder = DistributedApplication.CreateBuilder(args);

// SQL Server + DefaultConnection database. The database resource name is
// "DefaultConnection" so Aspire injects ConnectionStrings__DefaultConnection
// into every consumer, matching what TrainingProject.Api reads via
// GetConnectionString("DefaultConnection"). Container lifetime persists so
// EF migrations and seed data survive restarts during development.
var sql = builder.AddSqlServer("sql")
    .WithLifetime(ContainerLifetime.Persistent);
var trainingDb = sql.AddDatabase("DefaultConnection");

// Azure Service Bus emulator with topic + subscriptions matching the Api's
// production topology. Without these declared, the emulator container fails
// to boot and WaitFor(serviceBus) deadlocks downstream consumers. Mirrors
// docs/service-bus-emulator-config.json.
// AMQP host port pinned to 5672 to dodge Windows' Hyper-V/WSL/Docker TCP
// exclusion ranges in the dynamic (49152+) range, which crash DCP's port
// allocator with "Service ServiceBus-emulatorhealth should have valid
// address at this point".
var serviceBus = builder.AddAzureServiceBus("ServiceBus")
    .RunAsEmulator(e => e.WithHostPort(5672));
var trainingEvents = serviceBus.AddServiceBusTopic("training-events");
trainingEvents.AddServiceBusSubscription("training-result-notification");
trainingEvents.AddServiceBusSubscription("training-certificate");

// Azurite blob storage emulator for certificate PDFs.
var storage = builder.AddAzureStorage("storage")
    .RunAsEmulator();
var blobs = storage.AddBlobs("BlobStorage");

// Note: a Redis container integration (Aspire.Hosting.Redis) exists but is
// not wired here because the Api's Cache:Mode defaults to "None" and the
// solution does not require distributed cache for local Aspire dev. Add
// .WithReference(redis) and Cache:Mode=Redis env override if needed later.

// Grafana Tempo trace store + Grafana UI for local dev. Services already
// export OTLP when OTEL_EXPORTER_OTLP_ENDPOINT is set (see ServiceDefaults
// AddOpenTelemetryExporters). Wire the host apps at Tempo's OTLP gRPC
// receiver so every request span lands somewhere browsable. Prod/CI
// untouched: this only runs when the AppHost orchestrates the stack.
var tempo = builder.AddContainer("tempo", "grafana/tempo", "2.6.1")
    .WithBindMount("observability/tempo.yaml", "/etc/tempo/tempo.yaml", isReadOnly: true)
    .WithArgs("-config.file=/etc/tempo/tempo.yaml")
    .WithEndpoint(targetPort: 4317, scheme: "http", name: "otlp-grpc")
    .WithEndpoint(targetPort: 4318, scheme: "http", name: "otlp-http")
    .WithEndpoint(targetPort: 3200, scheme: "http", name: "tempo-http");

builder.AddContainer("grafana", "grafana/grafana", "11.3.0")
    .WithBindMount(
        "observability/grafana-datasources.yaml",
        "/etc/grafana/provisioning/datasources/datasources.yaml",
        isReadOnly: true)
    // Anonymous Admin is fine for a dev-only container that never leaves the
    // Aspire DCP bridge network; keeps the browser session login-free.
    .WithEnvironment("GF_AUTH_ANONYMOUS_ENABLED", "true")
    .WithEnvironment("GF_AUTH_ANONYMOUS_ORG_ROLE", "Admin")
    .WithEnvironment("GF_AUTH_DISABLE_LOGIN_FORM", "true")
    // Grafana provisioning YAML supports $VAR substitution at load time.
    // Resolve the Tempo URL through Aspire's endpoint reference rather than
    // hardcoding `http://tempo:3200` so the datasource keeps working if DCP
    // ever stops publishing resource names onto a shared container network.
    .WithEnvironment("TEMPO_URL", tempo.GetEndpoint("tempo-http"))
    .WithEndpoint(targetPort: 3000, scheme: "http", name: "http")
    .WaitFor(tempo);

var api = builder.AddDotnetProject("api", "../TrainingProject.Api/TrainingProject.Api.csproj")
    .WithReference(trainingDb)
    .WaitFor(trainingDb)
    .WithReference(serviceBus)
    .WaitFor(serviceBus)
    .WithReference(blobs)
    .WaitFor(blobs)
    // Api Program.cs rejects startup when JwtSettings:SecretKey < 32 chars or
    // contains "REPLACE". appsettings.json ships with a REPLACE_ME placeholder
    // so local dev pulls the real key from user-secrets / env — Aspire runs
    // (local + CI smoke) have no user-secrets, so inject an ephemeral key.
    // Not a real secret: Aspire-only JWTs are signed with this and never leave
    // the dev/test host.
    .WithEnvironment("JwtSettings__SecretKey", "aspire-local-dev-only-key-not-a-real-secret-please")
    // SeedData throws at startup when AdminSettings:Password is missing;
    // appsettings.json ships it empty so local dev pulls from user-secrets.
    // Aspire runs (local + CI) have no user-secrets, so inject the default
    // dev admin credential. Matches CLAUDE.md seeded admin convention.
    .WithEnvironment("AdminSettings__Password", "Admin123!")
    .WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", tempo.GetEndpoint("otlp-grpc"))
    .WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", "grpc")
    .WaitFor(tempo);

builder.AddDotnetProject("web", "../TrainingProject.Web/TrainingProject.Web.csproj")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", tempo.GetEndpoint("otlp-grpc"))
    .WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", "grpc");

builder.AddDotnetProject("admin", "../TrainingProject.Web.Admin/TrainingProject.Web.Admin.csproj")
    .WithReference(api)
    .WaitFor(api)
    .WithEnvironment("OTEL_EXPORTER_OTLP_ENDPOINT", tempo.GetEndpoint("otlp-grpc"))
    .WithEnvironment("OTEL_EXPORTER_OTLP_PROTOCOL", "grpc");

builder.Build().Run();
