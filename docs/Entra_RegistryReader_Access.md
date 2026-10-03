# Registry Reader Access — Entra ID app registration

Deployment prerequisite for reading the population-registry workbook
(`מרשם אוכלוסין`) from SharePoint/OneDrive.

**Shareable page for IT:**
<https://claude.ai/code/artifact/c29c6471-b371-40d6-a89a-3b1c0701e3fe>

The page is private until shared from its own share menu. The content below is
the same procedure, kept in the repository so the deployment does not depend on
that link staying reachable.

---

## Why this exists

The registry file is `מרשם אוכלוסין` data and **must never be copied to disk**.
`FamilyRegistryService` therefore reads it through `IRegistryFileSource`, which
has two implementations:

| `RegistrySource` | Implementation | Reads from |
|---|---|---|
| `disk` (default) | `DiskRegistryFileSource` | a local or synced folder |
| `graph` | `GraphRegistryFileSource` | SharePoint/OneDrive, into memory only |

In production the value is `graph`. The workbook is downloaded into a
`MemoryStream`, parsed by ClosedXML, and discarded. Nothing from the registry is
written to disk or to the database — the eligibility decision stores only dates,
percentages and amounts on `tbDiscountRequests`.

A SharePoint **URL** in `FamilyRegistryFile` does not work and never will: the
disk reader takes a file name. The app detects this and says so rather than
concatenating the URL onto the folder path.

---

## What IT must provide

Four values: **Tenant ID**, **Client ID**, **Client Secret**, **Drive ID**.

### 1. Create the app registration

Entra admin center → **App registrations** → **New registration**

| Field | Value |
|---|---|
| Name | `MunicipalDiscount-RegistryReader` |
| Account types | Single tenant |
| Redirect URI | none — it is a daemon, no user signs in |

Record the **Directory (tenant) ID** and **Application (client) ID**.

### 2. Create a client secret

**Certificates & secrets** → **New client secret**, 24-month expiry.

Copy the **Value** immediately — Entra shows it once. Record the expiry date:
when the secret lapses the page stops reading the file, with no other warning.

### 3. Add the API permission

**API permissions** → **Add a permission** → **Microsoft Graph** →
**Application permissions** → `Sites.Selected` → Add → **Grant admin consent**.

> Do **not** add `Files.Read.All` or `Sites.Read.All`. Either would let the
> application read every site in the tenant. `Sites.Selected` is what keeps a
> leaked secret contained to one library.

### 4. Grant the app access to that one library — easily missed

`Sites.Selected` on its own grants access to **nothing**. The site-level grant
must be made through Graph; there is no portal UI. Use Graph Explorer as an
administrator holding `Sites.FullControl.All`.

Get the site id:

```http
GET https://graph.microsoft.com/v1.0/sites/sakhninmuni-my.sharepoint.com:/personal/emads_sakhnin_muni_il
```

Grant read to the application:

```http
POST https://graph.microsoft.com/v1.0/sites/{site-id}/permissions
Content-Type: application/json

{
  "roles": ["read"],
  "grantedToIdentities": [
    { "application": {
        "id": "<client-id>",
        "displayName": "MunicipalDiscount-RegistryReader"
    } }
  ]
}
```

Skip this and every later call returns `403`, even though the portal shows the
permission granted and consented.

### 5. Get the drive id

```http
GET https://graph.microsoft.com/v1.0/sites/{site-id}/drives
```

Take the `id` of the **Documents** drive — the one whose `webUrl` ends in the
folder holding the workbook.

---

## Deployment steps once the values arrive

1. On the **server**, run `MunicipalDiscount.SecretsSetup.exe`, paste the client
   secret, copy the encrypted output. The plain secret is never stored.
2. In `tbMainParameters` (מסך ניהול פרמטרים) set:

| Key | Value |
|---|---|
| `RegistrySource` | `graph` |
| `RegistryGraphTenantId` | Directory (tenant) ID |
| `RegistryGraphClientId` | Application (client) ID |
| `RegistryGraphSecret` | **DPAPI-encrypted** secret from step 1 |
| `RegistryGraphDriveId` | Documents drive id |
| `RegistryGraphPath` | path **inside** the drive, e.g. `GVIA/רישום אוכלוסין.xlsx` — may contain `{client}` for per-client files |
| `FamilyRegistryFile` | clear it — only used by the disk source |

3. Restart the web application.
4. Verify: open the eligibility page, enter a client number, press `חיפוש`.
   Family members appearing means the chain works end to end.

### Secret rotation

The client secret expires. Put its expiry date in the operations calendar —
when it lapses the symptom is `שגיאה באימות מול הענן (401)` and the fix is to
issue a new secret, re-encrypt it and update `RegistryGraphSecret`. No code
change and no restart of anything else.

---

## Open recommendation

The workbook currently sits in a **personal OneDrive**
(`/personal/emads_sakhnin_muni_il/`).

`Sites.Selected` is designed to be granted against a SharePoint *site*;
granting it against a personal site works but is harder to audit. More
importantly, registry data tied to one employee's account moves — or disappears
— when that account does.

Moving the file to a proper document library makes steps 4 and 5 routine. Only
`RegistryGraphDriveId` changes on our side.
