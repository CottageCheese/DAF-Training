# Azure deployment

The repository includes a manually triggered GitHub Actions workflow at `.github/workflows/azure-deploy.yml`. It publishes the .NET 10 API, public MVC app, and admin MVC app to three App Service apps, builds the Angular SPA, and deploys it to an Azure Static Web App. It deploys the current `main` branch only and does not create Azure resources or configure application settings for you.

## Azure resources

Create these resources in a region and subscription that support the desired free offers:

1. Three App Service web apps for the API, public MVC site, and admin MVC site. Select the .NET 10 runtime and Free F1 plan where offered. Each app has its own `*.azurewebsites.net` hostname.
2. One Azure Static Web App on its Free plan for the Angular site.
3. A new Azure SQL Database using the free offer for the API. Choose **Auto-pause the database until next month** when the free allowance is reached.

App Service F1 is intended for learning and evaluation, not production workloads; it has no SLA and enforces usage quotas. Check current regional availability, subscription eligibility, quotas, and pricing for each free offer in the Azure portal before creating resources. Azure SQL's free offer is for eligible new databases; when its allowance is exhausted with auto-pause selected, the database becomes unavailable until the allowance resets. A budget alert is a notification, not a spending cap. Review the offer and cost-management settings before proceeding.

The API applies EF migrations and seeds data on startup. Its SQL identity therefore needs the database permissions required to create and alter schema objects. Set the API's SQL firewall rules to allow its App Service outbound IP addresses; avoid opening the database to all networks. The MVC apps can run with their default in-memory session cache, but their sessions are lost on process restart and aren't shared. For persistent/shared sessions, set `ConnectionStrings__SessionConnection` to an appropriate SQL connection and allow the outbound IP addresses of both MVC apps in the SQL firewall; the app creates a `dbo.SessionCache` table at startup, which also requires schema permissions and consumes database allowance.

Redis, Service Bus, Blob Storage, and SMTP are optional integrations and are not needed for this deployment. Leave them disabled unless you have separately provisioned and cost-checked those services. The Free App Service quotas can stop apps temporarily when exceeded; the Angular SPA then won't be able to reach the API.

## Configure application settings

In each App Service, open **Settings → Environment variables** and add the settings below. Use environment-variable names with double underscores; ASP.NET Core treats `__` as a section separator. Do not commit credentials to `appsettings*.json`.

### API app

Set these settings:

| Name | Value |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ConnectionStrings__DefaultConnection` | Azure SQL connection string for the application database |
| `JwtSettings__SecretKey` | A randomly generated secret of at least 32 characters |
| `AdminSettings__Email` | Initial administrator email |
| `AdminSettings__Password` | Strong initial administrator password |
| `AllowedOrigins__0` | Exact HTTPS origin of the Angular Static Web App, without a trailing slash |

Add more allowed origins as `AllowedOrigins__1`, `AllowedOrigins__2`, etc. only if other browser-based clients need direct API access. The MVC apps call the API server-to-server and do not require CORS entries for that communication. The initial admin account is created only if it does not already exist; changing `AdminSettings__Password` later does not reset that account's password. Configure the admin password before the first API startup.

The API exposes `GET /health`; it includes a database connectivity check. After deployment, verify `https://<api-app-name>.azurewebsites.net/health`.

### Public and admin MVC apps

Set the following settings on **both** MVC apps:

| Name | Value |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ApiSettings__BaseUrl` | `https://<api-app-name>.azurewebsites.net` |

Do not add a trailing slash or API path to `ApiSettings__BaseUrl`. If the MVC apps should use SQL-backed session storage instead of process-local memory, set `ConnectionStrings__SessionConnection` on both apps to the SQL connection string. On the Free plan, expect cold starts and session loss when an app restarts; don't rely on process-local sessions for durable state.

## GitHub deployment authentication

The workflow uses OpenID Connect (OIDC) for App Service deployments and a Static Web Apps deployment token for Angular. It doesn't use publish profiles or provision Azure resources.

1. In GitHub, create an environment named `azure-production`. Restrict its deployment branches to `main` and, where appropriate, require a reviewer before a deployment.
2. Create or select a Microsoft Entra application/service principal for GitHub Actions and add a federated credential with:
   - Issuer: `https://token.actions.githubusercontent.com`
   - Subject: `repo:<OWNER>/DAF-Training:environment:azure-production`
   - Audience: `api://AzureADTokenExchange`
3. Grant the identity the `Website Contributor` role on the resource group containing only these three App Service apps (or scope the role assignments to the individual apps). Use the narrowest scope that allows deployments.
4. In the GitHub `azure-production` environment, add these **secrets**:

   | Secret | Value |
   | --- | --- |
   | `AZURE_CLIENT_ID` | Entra application/client ID |
   | `AZURE_TENANT_ID` | Entra tenant ID |
   | `AZURE_SUBSCRIPTION_ID` | Azure subscription ID |
   | `AZURE_STATIC_WEB_APPS_API_TOKEN` | Deployment token for the target Static Web App |

5. Add these **variables** to the same GitHub environment:

   | Variable | Value |
   | --- | --- |
   | `AZURE_API_APP_NAME` | App Service name for the API |
   | `AZURE_WEB_APP_NAME` | App Service name for the public MVC app |
   | `AZURE_ADMIN_APP_NAME` | App Service name for the admin MVC app |
   | `AZURE_API_BASE_URL` | HTTPS API origin, e.g. `https://<api-app-name>.azurewebsites.net` |

Get the Static Web Apps token from that resource's deployment token management page in the Azure portal. Store it only as a GitHub environment secret, not in the repository or workflow file.

## Deploy

After the Azure resources, app settings, GitHub environment, OIDC trust, secrets, and variables are ready:

1. Push the workflow and `main` branch changes to GitHub.
2. In GitHub, open **Actions → Deploy to Azure → Run workflow** and select `main`.
3. Confirm any required environment approval, then review the workflow logs for successful deployments of all four apps.

The workflow builds the Angular app with `AZURE_API_BASE_URL` written to the generated `assets/config.json`; the value must be an HTTPS origin with no path. `training-angular/public/staticwebapp.config.json` enables client-side route fallback while excluding static assets, so a missing asset remains a 404 instead of returning the SPA HTML.