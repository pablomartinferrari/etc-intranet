# Sales Entra app roles

Phase 1 adds two application roles on the **API** app registration. The SPA does not need its own copies. Assign them in Entra **before** setting `Sales__EnforceRoles=true`.

Until that flag is true, every signed-in user keeps the current Sales access (Bids, Pipeline, Prompt library, Prompt test bench when its own flag is on, close-out).

## Roles

| Value | Who | What it allows |
|-------|-----|----------------|
| `Sales.Read` | Staff who should see Bids, Pipeline, Prompt library, and Prompt test bench | GET recommendations, opportunity detail, pipeline, CLEATUS status, skills, saved searches, run search, test-bench propose/run |
| `Sales.Write` | Staff who close out pursuits and create shared prompts | Everything in Read, plus POST close-out, GET `/api/cleat/audit`, and create/duplicate prompts |

`Sales.Write` implies read. A user with only `Sales.Read` cannot close out, view the audit log, or create prompts once enforcement is on. They can still edit or delete a skill or saved search they own.

## API app registration manifest

Add these objects to `appRoles` (keep any existing roles). The `id` values are stable GUIDs for this intranet; do not regenerate them after assignment.

```json
{
  "appRoles": [
    {
      "allowedMemberTypes": ["User"],
      "description": "View Sales Bids and Pipeline (CLEATUS reads).",
      "displayName": "Sales Read",
      "id": "8c3e6b1a-4d2f-4a91-9e0c-1f7b2a6d5c44",
      "isEnabled": true,
      "value": "Sales.Read"
    },
    {
      "allowedMemberTypes": ["User"],
      "description": "Close out pursuits and other CLEATUS pipeline writes.",
      "displayName": "Sales Write",
      "id": "b19f0e27-6c58-4d14-a8e3-2c9d47f1a0b5",
      "isEnabled": true,
      "value": "Sales.Write"
    }
  ]
}
```

## Assign and enforce

1. Azure portal → the **API** app registration → **App roles** → create the two roles above if they are not already there.
2. **Enterprise applications** → the same API app → **Users and groups** → assign people or groups to Sales Read and/or Sales Write.
3. Confirm tokens include `"roles": ["Sales.Read"]` (or Sales.Write). Users must sign in again after assignment.
4. Set App Setting / user secret `Sales__EnforceRoles=true` (or `Sales:EnforceRoles` in configuration).
5. Keep it **false** in every environment until step 2 is done, or everyone loses Sales until they have a role.

Local override:

```powershell
cd src/api
dotnet user-secrets set "Sales:EnforceRoles" "false"
```

Azure:

```powershell
az webapp config appsettings set `
  --resource-group rg-intranet-dev `
  --name "<web-app-name>" `
  --settings Sales__EnforceRoles="true"
```

## Token claim

Microsoft Identity Web maps Entra app roles onto `ClaimTypes.Role` / `roles`. The intranet policies `SalesRead` and `SalesWrite` check those claims only when `Sales__EnforceRoles` is true.
