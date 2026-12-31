# Day 16 deployment

```
Browser -> quotes-dashboard (Static Web App, Free)      Angular files
Browser -> quotes-bff (Container App) -> quotes-api (Container App) -> Azure SQL
           user JWT, CORS               both tokens
```

| | |
|---|---|
| Site | https://zealous-plant-0351f3600.3.azurestaticapps.net |
| Proxy | https://quotes-bff.proudtree-6bd67444.centralindia.azurecontainerapps.io |
| API | https://quotes-api.proudtree-6bd67444.centralindia.azurecontainerapps.io (only the proxy may call `/api`) |
| Resource group | `rg-dev`; the Container Apps environment is `thinkschool-env` in `thinkschool-rg` |

## The two identities

| Header (proxy to API) | Proves | Checked by |
|---|---|---|
| `Authorization` | the caller is `quotes-bff`: Managed Identity token with app role `Quotes.Proxy` | `QuotesApi/Auth/WorkloadIdentity.cs` |
| `X-User-Authorization` | who the user is: the JWT the browser sent | the existing `SmartJwt` scheme and policies |

- The proxy's token never counts as a user, so it cannot create, open or delete a quote by itself.
- If the API rejects the proxy itself, the browser gets a 502, not a 401: a 401 would log the user out.
- `WorkloadIdentity:Required` defaults to true in Azure and false in Development and Testing. Local
  development is unchanged: `ng serve` calls the API directly.

## Redeploy

ACR Tasks are blocked on this subscription, so images are built locally. Publish them one at a time:
parallel publishes failed on the shared layer cache. Use a new tag each time.

```bash
az acr login -n cri4nv7f7t3vrnq
dotnet publish QuotesBff -c Release --os linux --arch x64 -t:PublishContainer \
  -p:ContainerRegistry=cri4nv7f7t3vrnq.azurecr.io -p:ContainerImageTag=<tag>
az containerapp update -n quotes-bff -g rg-dev --image cri4nv7f7t3vrnq.azurecr.io/quotes-bff:<tag>
```

The API is the same with `QuotesApi` and `quotes-api`. If a push stalls on the base layers, copy them inside Azure first:
`az acr import -n cri4nv7f7t3vrnq --source mcr.microsoft.com/dotnet/aspnet:10.0 --image <repository>:aspnet-10.0 --force`

The frontend is deployed by `.github/workflows/deploy-day16-frontend.yml`.

## Roll back the API

The image before this deployment is `quotes-api:azd-deploy-1796986765` (built from day-5). It ignores
the proxy's token, but it also ignores `X-User-Authorization`, so everything that needs a login fails
through the proxy. Only the public list works.

## Custom domain (pending)

After adding the domain to the Static Web App, also allow its origin on the proxy:
`az containerapp update -n quotes-bff -g rg-dev --set-env-vars "Cors__AllowedOrigins__1=https://<domain>"`
