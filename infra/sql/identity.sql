-- Run once per regional database, signed in as the Entra SQL admin.
-- Replace the name with the web app's managed identity before executing.

CREATE USER [wicket-id] FROM EXTERNAL PROVIDER;
ALTER ROLE db_datareader ADD MEMBER [wicket-id];
ALTER ROLE db_datawriter ADD MEMBER [wicket-id];
GO
