# FQ Büro – Pult-Reservation

Web-App (auch als PWA aufs Handy installierbar), mit der Mitarbeitende und Gäste Pulte im Büro reservieren und sich beim Betreten des Büros anmelden (Check-in).

- **Frontend:** React 19 + TypeScript + Vite, PWA (`ClientApp/`)
- **Backend:** ASP.NET Core 10, Minimal APIs (`Program.cs`, `Web/`, `Application/`)
- **Daten:** Azure SQL über EF Core (`Infrastructure/`)
- **Login:** Microsoft Entra ID (Mitarbeitende) und Gast-Login per E-Mail-Link
- **E-Mail:** Azure Communication Services
- **Hosting:** Azure App Service Builder (`builder.yaml`, Port 8080, Health-Check `/health`)

## Funktionen

| Bereich | Was es kann |
| --- | --- |
| Plan | Grundriss mit allen Pulten, eingefärbt nach Verfügbarkeit für Tag und Zeitraum. Auf dem Handy zusätzlich als Liste. |
| Reservieren | In 30-Minuten-Schritten, für sich selbst oder für andere Personen (auch neue Gäste per E-Mail). Tagesbelegung als antippbare Zeitleiste. |
| Serien | Wiederkehrend, z. B. jeden Montag oder Mo/Mi alle 2 Wochen, bis zu einem Datum. Mit Vorschau, belegte Termine werden übersprungen. |
| Fest vergebene Pulte | Im Admin einer Person zuweisen. Diese Pulte sind nicht reservierbar. |
| Check-in | Für Personen ohne Schlüssel, per QR-Code beim Eingang (`/checkin?src=qr`) oder in der App. Auch ohne Reservation möglich, ein Pult kann optional gleich mitgebucht werden. Die Erklärung muss akzeptiert werden, die Version wird gespeichert. Beim Auschecken wird das Pult für den Rest des Tages freigegeben. |
| E-Mails | Bestätigung bei Reservation, Serie, Storno und Check-in. Immer mit den Verhaltensregeln. Wer für jemand anderen bucht, erhält eine Kopie. |
| Admin | Grundriss hochladen (PNG/JPG/WebP), Pulte per Drag-and-drop platzieren, mehrere Bereiche/Stockwerke. Benutzer verwalten (Schlüssel, Admin, aktiv), Texte bearbeiten (Check-in-Erklärung, Verhaltensregeln), Anwesenheitsliste mit CSV-Export, QR-Aushang zum Drucken. |

Sicherheit: Session-Cookie (HttpOnly, SameSite=Lax), keine Tokens im Browser, CSRF-Schutz über den Header `X-CSRF`, serialisierte Transaktion gegen Doppelbuchungen. Gäste sehen keine Namen anderer Personen.

## Projektstruktur

```
Program.cs                 Einstieg
Domain/                    Entitäten
Application/               Geschäftslogik (Buchungen, Serien, Check-in, E-Mail-Texte), In-Memory-Store
Web/                       API-Endpunkte, Auth (Cookie, Gast-Link), Rechte
Infrastructure/            EF Core/Azure SQL, Entra ID (OIDC), Azure Communication Services
ClientApp/                 React-App (Quellcode)
wwwroot/                   Gebaute React-App (wird committet, siehe unten)
```

## Lokal entwickeln

Voraussetzungen: .NET 10 SDK und Node.js 22+.

```sh
# Terminal 1 – Backend im Demo-Modus (In-Memory-Daten, Entwickler-Login, E-Mails im Log)
dotnet run --environment Development

# Terminal 2 – Frontend mit Hot Reload
cd ClientApp
npm install
npm run dev          # http://localhost:5173 (leitet /api und /auth an :8080 weiter)
```

Auf der Login-Seite erscheint im Development-Modus «Entwickler-Anmeldung»: eine beliebige E-Mail eingeben, optional mit Admin- oder Schlüssel-Rechten. Versandte E-Mails stehen im Konsolen-Log und unter `/api/dev/mails`.

Nach Änderungen am Frontend den Build aktualisieren und committen:

```sh
cd ClientApp && npm run build   # schreibt nach ../wwwroot
```

> `wwwroot/` wird bewusst committet. So funktioniert das Deployment auch dann, wenn die Build-Umgebung kein Node.js hat. Ist Node vorhanden, baut `dotnet publish -c Release` das Frontend automatisch neu (abschaltbar mit `-p:SkipClientBuild=true`).

## Einrichtung in Azure

### 1. Azure SQL

1. Azure SQL Database anlegen (für den Start reicht ein Serverless-Tarif).
2. Verbindungszeichenfolge als Variable `ConnectionStrings__Default` setzen. Empfohlen ist die Managed Identity der App:
   `Server=tcp:<server>.database.windows.net,1433;Database=<db>;Authentication=Active Directory Default;Encrypt=True;`
   Der Managed Identity in der Datenbank Rechte geben (`CREATE USER [<app-name>] FROM EXTERNAL PROVIDER; ALTER ROLE db_owner ADD MEMBER [<app-name>];`).
3. **Vor dem ersten Produktiv-Deployment einmal die Migration erzeugen und committen:**
   ```sh
   dotnet tool install --global dotnet-ef
   dotnet ef migrations add InitialCreate --output-dir Infrastructure/Migrations
   ```
   Beim Start wendet die App ausstehende Migrationen automatisch an. Ohne Migrationen legt sie das Schema mit `EnsureCreated` an. Das reicht zum Testen, macht spätere Schemaänderungen aber schwierig.

### 2. Entra ID (Microsoft-Login)

1. Unter Entra ID → App-Registrierungen eine neue Registrierung anlegen (*nur Konten in diesem Organisationsverzeichnis*).
2. Umleitungs-URI (Plattform «Web»): `https://<ihre-app>/signin-oidc`
3. Ein Client-Geheimnis erstellen.
4. Variablen setzen: `AzureAd__TenantId`, `AzureAd__ClientId`, `AzureAd__ClientSecret`.
5. Optional, damit die E-Mail sicher im Token steht: unter Tokenkonfiguration den optionalen Claim `email` hinzufügen. Ohne diesen Claim wird `preferred_username` (UPN) verwendet.

### 3. Azure Communication Services (E-Mail)

1. Eine Communication-Services-Ressource und eine Email-Communication-Ressource mit Domäne anlegen (Azure-verwaltete Domäne oder eigene, z. B. `firma.ch`) und beide verbinden.
2. Variablen setzen:
   - `Email__AcsConnectionString` (oder `Email__AcsEndpoint` mit Managed Identity und der Rolle «Communication and Email Service Owner»)
   - `Email__SenderAddress`, z. B. `DoNotReply@<domain>`
   - optional `Email__ReplyTo`, z. B. `buero@firma.ch`

### 4. App-Einstellungen

| Variable | Beispiel | Zweck |
| --- | --- | --- |
| `Office__Name` | `FQ Büro` | Name in App und E-Mails |
| `Office__PublicBaseUrl` | `https://buero.firma.ch` | Links in E-Mails und im QR-Code |
| `Office__AdminEmails__0` | `markus@firma.ch` | Wird beim nächsten Login Admin |
| `Office__EmployeeEmailDomains__0` | `firma.ch` | Diese Domänen müssen sich mit Microsoft anmelden, nicht per Gast-Link |
| `Office__OpenFrom` / `Office__OpenTo` | `06:00` / `22:00` | Buchbarer Zeitraum |
| `Office__MaxDaysAhead` | `90` | Einzelbuchungen max. so viele Tage im Voraus |
| `Office__MaxSeriesDays` | `365` | Serien max. so weit in die Zukunft |
| `Auth__GuestLinkMinutes` | `20` | Gültigkeit des Gast-Anmeldelinks |

In Produktion startet die App nur, wenn Datenbank und E-Mail konfiguriert sind (Fail-fast). Ohne Entra-Konfiguration ist nur der Gast-Login aktiv.

### 5. Deployment (App Service Builder)

Wie bisher: Commit auf `main` pushen, im Builder-Portal deployen. `builder.yaml` startet `dotnet FqOfficeReservation.dll` auf Port 8080 mit Health-Check `/health`.

### 6. Nach dem ersten Login

1. Mit einem Konto aus `Office__AdminEmails` anmelden → **Admin**.
2. **Grundriss & Pulte:** Plan hochladen (PDF vorher als PNG exportieren), die Beispiel-Pulte P01–P24 verschieben, umbenennen oder löschen und feste Pulte zuweisen.
3. **Benutzer:** Bei Personen mit Büroschlüssel «Schlüssel» anhaken. Alle anderen müssen einchecken.
4. **Texte:** Check-in-Erklärung und Verhaltensregeln anpassen (die Standardtexte sind Vorlagen).
5. **QR-Code:** Aushang drucken und beim Eingang aufhängen.

## PWA aufs Handy

- **iPhone (Safari):** Teilen → «Zum Home-Bildschirm»
- **Android (Chrome):** Menü → «App installieren»

Der Service Worker speichert nur die App-Oberfläche zwischen. Reservationen und Login gehen immer übers Netz.

## Tests

```sh
bash scripts/smoke-test.sh
```

Das Skript baut die App, startet sie im In-Memory-Modus und prüft Health-Check, SPA-Auslieferung, PWA-Manifest, Login-Schutz, CSRF-Schutz und 404-Verhalten. Die GitHub Action `validate.yml` führt es bei jedem Push und Pull Request aus.

## Datenschutz

Gespeichert werden Name, E-Mail, Reservationen und Check-ins (Zeitpunkt, akzeptierte Version der Erklärung). Die Anwesenheitsliste ist nur für Admins sichtbar. Wie lange Check-in-Daten aufbewahrt werden, legt ihr intern fest. Eine automatische Löschung ist noch nicht eingebaut.
