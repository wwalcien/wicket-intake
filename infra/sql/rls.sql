-- Production backstop. Run as a login that is not the table owner, after the schema exists.
-- The local demo uses sa, and the table owner bypasses row-level security, so this script is not applied there.
-- The application must SET SESSION_CONTEXT and must clear it when the connection returns to the pool.

CREATE OR ALTER FUNCTION dbo.fn_tenant_predicate(@TenantId uniqueidentifier)
RETURNS TABLE
WITH SCHEMABINDING
AS
RETURN SELECT 1 AS ok
WHERE @TenantId = CAST(SESSION_CONTEXT(N'TenantId') AS uniqueidentifier);
GO

DECLARE @tables TABLE (name sysname);
INSERT INTO @tables (name) VALUES
  (N'Memberships'),
  (N'Cases'),
  (N'Answers'),
  (N'Documents'),
  (N'ChangeRequests'),
  (N'Messages'),
  (N'AiRuns'),
  (N'AccessEvents'),
  (N'Consents');

DECLARE @name sysname;
DECLARE tables CURSOR LOCAL FAST_FORWARD FOR SELECT name FROM @tables;
OPEN tables;
FETCH NEXT FROM tables INTO @name;
WHILE @@FETCH_STATUS = 0
BEGIN
  IF NOT EXISTS (SELECT 1 FROM sys.security_predicates p JOIN sys.security_policies pol ON pol.object_id = p.object_id WHERE pol.name = N'tenant_isolation' AND p.target_object_id = OBJECT_ID(@name))
  BEGIN
    IF NOT EXISTS (SELECT 1 FROM sys.security_policies WHERE name = N'tenant_isolation')
      EXEC(N'CREATE SECURITY POLICY dbo.tenant_isolation WITH (STATE = OFF);');
    EXEC(N'ALTER SECURITY POLICY dbo.tenant_isolation ADD FILTER PREDICATE dbo.fn_tenant_predicate(TenantId) ON dbo.' + @name + N', ADD BLOCK PREDICATE dbo.fn_tenant_predicate(TenantId) ON dbo.' + @name + N' AFTER INSERT;');
  END
  FETCH NEXT FROM tables INTO @name;
END
CLOSE tables;
DEALLOCATE tables;
GO

ALTER SECURITY POLICY dbo.tenant_isolation WITH (STATE = ON);
GO
