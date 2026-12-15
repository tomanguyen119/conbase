-- Rollback of V030__user_preferences.sql (run with the migration account). Users' saved menu layouts are removed;
-- the menu falls back to the default layout. Export first (SELECT … FROM core.UserPreference) if they must be kept.
IF OBJECT_ID(N'core.UserPreference', N'U') IS NOT NULL DROP TABLE core.UserPreference;
IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NOT NULL DELETE FROM dbo.SchemaVersion WHERE Version = 30;
