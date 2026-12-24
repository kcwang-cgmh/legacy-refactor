# WebAPI Project Scaffold Guide

## Step 1: Create Project

```bash
dotnet new globaljson --sdk-version 10.0.100 --roll-forward latestFeature   # 鎖定 .NET 10 SDK
dotnet new webapi -n Api -o api/ --use-controllers --no-openapi
dotnet new sln -n LegacyRefactor -o .
dotnet sln add api/Api.csproj
```

## Step 2: Install NuGet Packages

```text
cd api
dotnet add package Dapper
dotnet add package Oracle.ManagedDataAccess.Core
dotnet add package FluentValidation.AspNetCore
dotnet add package Serilog.AspNetCore --version "10.*"
dotnet add package Serilog.Sinks.Console
dotnet add package Swashbuckle.AspNetCore --version "10.*"
```

> 套件主版號須與目標框架一致：未指定版本時會安裝到 .NET 11 用的 11.x，導致版本衝突或無法建置。
> `--no-openapi` 用於避免內建 OpenAPI 套件與 Swashbuckle 重複。

## Step 3: Create Folder Structure

```text
cd api
mkdir -p Controllers Services Models/Entities Models/DTOs Data/Repositories Data/Sql Middleware Extensions Validators
```

## Step 4: Configure Program.cs

See [code-templates/program-cs.md](code-templates/program-cs.md) for the full template.

## Step 5: Create Foundation Files

1. `ApiResponse<T>` — Standardized response wrapper
2. `IDbConnection` registration — `OracleConnection` via DI (see `program-cs.md`)
3. `BaseRepository` — Dapper base class (see `code-templates/repository-template.md`)
4. `ExceptionHandlingMiddleware` — Global error handling
5. `ServiceCollectionExtensions` — DI registration helper

## Step 5b: Create Test Project

```bash
dotnet new xunit -n Api.Tests -o api.Tests/
dotnet add api.Tests/ reference api/
dotnet add api.Tests/ package Moq
dotnet add api.Tests/ package Microsoft.AspNetCore.Mvc.Testing --version "10.*"
dotnet sln add api.Tests/Api.Tests.csproj
mkdir -p api.Tests/Controllers api.Tests/Services api.Tests/Fixtures
```

## Step 6: Configure appsettings.json

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=ORASERVER;User Id=MYUSER;Password=MYPASS;"
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning"
    }
  },
  "AllowedHosts": "*",
  "Cors": {
    "AllowedOrigins": ["http://localhost:5173", "https://localhost:7001"]
  }
}
```

## Step 7: Verify

```bash
dotnet build
dotnet run --project api/
# Visit https://localhost:{port}/swagger to verify Swagger UI
```
