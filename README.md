# ProjectManagement

API documentation: https://project-management3.runasp.net/scalar/v1#description/introduction

OpenAPI schema: https://project-management3.runasp.net/openapi/v1.json

For an existing PostgreSQL database, apply `SQL/03_auth.sql`, `SQL/04_telegram.sql`, `SQL/05_roles.sql`, `SQL/06_role_permissions.sql`, `SQL/07_order_workflow.sql`, `SQL/08_report_templates.sql` and `SQL/09_password_version.sql` in that order before starting this API. `SQL/01_create_schema.sql` recreates tables and is for new or disposable databases.

Set the connection string and JWT signing key through server configuration. If the API sits behind a reverse proxy, set `ReverseProxy__KnownProxies` to the comma-separated IP addresses of the trusted proxies. The Telegram allowlist and rate limits use the resulting client IP.

The WPF client uses the login/refresh token pair and can generate a Telegram link. See [Telegram bot setup](TelegramBot/README.md). Admin manages roles and section visibility in WPF under **Roles and access**. The API reads current visibility from PostgreSQL, including for users who signed in before a permission change. Re-running `SQL/06_role_permissions.sql` preserves existing grants.

Admin and Director configure order states, transition roles and rules in **Order workflow**. Apply `SQL/07_order_workflow.sql` before starting the new API, then use the matching WPF client. The migration keeps existing orders and status history and installs the six default states and seven transitions. **Delete draft** discards unpublished workflow changes and restores the published definition in the editor.

Use **Reports → Report templates** in WPF. Admin and Director can save and edit shared templates. Other readers can generate a PDF from a permitted preset or template. The API returns the finished PDF to WPF and to Telegram. The template editor previews, saves, and prints PDF reports using live data and the current report settings. WPF can print reports and the selected order through the Windows print dialog. PDF periods and WPF report screens use `Europe/Kyiv`. For PDF rendering the server uses the Lato font bundled with QuestPDF.
