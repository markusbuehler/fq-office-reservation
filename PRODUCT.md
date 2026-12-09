# Product

## Platform

Web app and installable PWA (mobile first), ASP.NET Core 10 + React.

## Users and purpose

Office desk reservation for FQ: employees (Entra ID) and guests (e-mail link) reserve desks in 30-minute
slots, see the office floor plan, and – if they have no office key – check in when entering the office
(QR code at the entrance), accepting a versioned declaration. Admins maintain floor plans, desks,
permanent desk assignments, users (key holder / admin), texts and see the presence list.

## Constraints

- Port 8080, `/health` returns `OK`, deployed with App Service Builder (`builder.yaml`).
- Azure SQL (EF Core), Azure Communication Services for e-mail, Entra ID for employees.
- German (Swiss) UI and e-mails, office time zone Europe/Zurich.
