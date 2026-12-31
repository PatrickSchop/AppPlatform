IF COL_LENGTH(N'[dbo].[Projects]', N'Status') IS NULL
BEGIN
    ALTER TABLE [dbo].[Projects] ADD [Status] NVARCHAR(200) NOT NULL DEFAULT N'';
END

IF NOT EXISTS (SELECT * FROM sys.objects
               WHERE object_id = OBJECT_ID(N'[dbo].[ProjectShares]') AND type = N'U')
BEGIN
    CREATE TABLE [dbo].[ProjectShares] (
        [Id]        UNIQUEIDENTIFIER NOT NULL PRIMARY KEY DEFAULT NEWID(),
        [TokenHash] CHAR(64)         NOT NULL,
        [TenantId]  UNIQUEIDENTIFIER NOT NULL,
        [ProjectId] UNIQUEIDENTIFIER NOT NULL
    );

    CREATE UNIQUE INDEX [IX_ProjectShares_TokenHash] ON [dbo].[ProjectShares] ([TokenHash]);
END
