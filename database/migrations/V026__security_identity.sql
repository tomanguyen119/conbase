-- Enterprise security & zero trust (identity layer). Builds on what exists instead of duplicating it:
--   core.RefreshToken (rotation + family reuse detection)  → a family IS a session; sec.UserSession adds device data, last activity and revocation
--   core.LoginLog (every login attempt)                      → login history / Security_LoginAttempts
--   core.AppUser.FailedLoginCount / LockoutEndAt             → temporary lockout (never permanent)
--   core.AuditLog                                            → business audit; sec.SecurityEvent is the security event stream (SIEM-ready)
-- Secrets are never stored in clear: refresh tokens, QR secrets, OTPs, recovery codes, reset tokens, device keys and step-up tokens are SHA-256
-- hashes; the TOTP seed is AES-GCM encrypted (ISecretProtector, key from Security:SecretKey); passkeys store only the public key.
-- Rollback: database/rollback/V026__security_identity.down.sql (drops only the objects below; core tables are untouched).
IF SCHEMA_ID(N'sec') IS NULL EXEC(N'CREATE SCHEMA [sec]');
GO

-- ---------------------------------------------------------------- tenant security policy (only ever stricter than the system floor in config)
IF OBJECT_ID(N'sec.TenantPolicy', N'U') IS NULL
CREATE TABLE sec.TenantPolicy (
    TenantId bigint NOT NULL CONSTRAINT PK_sec_TenantPolicy PRIMARY KEY CLUSTERED,
    MfaMode nvarchar(20) NOT NULL CONSTRAINT DF_sec_TenantPolicy_MfaMode DEFAULT (N'OPTIONAL'),   -- OPTIONAL (enrolled users) · REQUIRED (everyone)
    MfaForAdmins bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_MfaAdmins DEFAULT (0),
    MfaForFinance bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_MfaFinance DEFAULT (0),
    MfaForSensitive bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_MfaSensitive DEFAULT (0),
    MfaOnNewDevice bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_MfaNewDevice DEFAULT (0),           -- users without a second factor confirm a new device by e-mail code
    TrustedDeviceDays int NOT NULL CONSTRAINT DF_sec_TenantPolicy_TrustDays DEFAULT (30),
    SessionMaxHours int NOT NULL CONSTRAINT DF_sec_TenantPolicy_SessionMax DEFAULT (336),
    IdleTimeoutMinutes int NOT NULL CONSTRAINT DF_sec_TenantPolicy_Idle DEFAULT (0),               -- 0 = off
    MaxSessionsPerUser int NOT NULL CONSTRAINT DF_sec_TenantPolicy_MaxSessions DEFAULT (0),        -- 0 = unlimited
    QrLoginEnabled bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_Qr DEFAULT (1),
    PasskeyEnabled bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_Passkey DEFAULT (1),
    EmailOtpEnabled bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_EmailOtp DEFAULT (1),
    PasswordMinLength int NOT NULL CONSTRAINT DF_sec_TenantPolicy_PwdLen DEFAULT (10),
    AlertOnNewDevice bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_AlertNew DEFAULT (1),
    IpAllowlist nvarchar(2000) NULL,                                                               -- CIDR list; NULL = any
    ExportRequiresStepUp bit NOT NULL CONSTRAINT DF_sec_TenantPolicy_ExportStepUp DEFAULT (0),
    UpdatedBy bigint NULL,
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_TenantPolicy_UpdatedAt DEFAULT (sysutcdatetime()),
    RowVersion rowversion NOT NULL,
    CONSTRAINT FK_sec_TenantPolicy_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT CK_sec_TenantPolicy_Mfa CHECK (MfaMode IN (N'OPTIONAL', N'REQUIRED')),
    CONSTRAINT CK_sec_TenantPolicy_Ranges CHECK (TrustedDeviceDays BETWEEN 0 AND 90 AND SessionMaxHours BETWEEN 1 AND 720
        AND (IdleTimeoutMinutes = 0 OR IdleTimeoutMinutes BETWEEN 15 AND 1440) AND MaxSessionsPerUser BETWEEN 0 AND 50
        AND PasswordMinLength BETWEEN 10 AND 64)
);
GO

-- ---------------------------------------------------------------- devices (a random device key in an HttpOnly cookie, stored hashed; never proof of identity)
IF OBJECT_ID(N'sec.UserDevice', N'U') IS NULL
CREATE TABLE sec.UserDevice (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_UserDevice PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    UserId bigint NOT NULL,
    DeviceKeyHash char(64) NOT NULL,
    DeviceName nvarchar(200) NOT NULL,
    Os nvarchar(60) NULL,
    Browser nvarchar(60) NULL,
    FirstIp nvarchar(64) NULL,
    LastIp nvarchar(64) NULL,
    FirstSeenAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserDevice_First DEFAULT (sysutcdatetime()),
    LastSeenAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserDevice_Last DEFAULT (sysutcdatetime()),
    TrustedUntil datetime2(3) NULL,           -- MFA may be skipped on this device until then (if the policy allows)
    RevokedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserDevice_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserDevice_UpdatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_UserDevice_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_UserDevice_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT UQ_sec_UserDevice_Key UNIQUE (UserId, DeviceKeyHash)
);
GO

-- ---------------------------------------------------------------- sessions: one per refresh-token family (sid claim of every access token)
IF OBJECT_ID(N'sec.UserSession', N'U') IS NULL
CREATE TABLE sec.UserSession (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_UserSession PRIMARY KEY CLUSTERED,
    SessionId uniqueidentifier NOT NULL,      -- = core.RefreshToken.FamilyId
    TenantId bigint NOT NULL,
    UserId bigint NOT NULL,
    DeviceId bigint NULL,
    AuthMethod nvarchar(20) NOT NULL,         -- PASSWORD · QR · PASSKEY
    MfaMethod nvarchar(20) NULL,              -- TOTP · EMAIL · RECOVERY · PASSKEY · QR · TRUSTED_DEVICE (NULL = single factor)
    IpAddress nvarchar(64) NULL,
    UserAgent nvarchar(500) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserSession_CreatedAt DEFAULT (sysutcdatetime()),
    LastSeenAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserSession_LastSeen DEFAULT (sysutcdatetime()),
    ExpiresAt datetime2(3) NOT NULL,          -- absolute lifetime (policy SessionMaxHours)
    RevokedAt datetime2(3) NULL,
    RevokedReason nvarchar(40) NULL,
    StepUpUntil datetime2(3) NULL,            -- re-authenticated (password or second factor) for sensitive actions until then
    MfaEnrollRequired bit NOT NULL CONSTRAINT DF_sec_UserSession_Enroll DEFAULT (0),  -- policy requires a second factor the user has not set up yet
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserSession_UpdatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_UserSession_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_UserSession_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_sec_UserSession_Device FOREIGN KEY (DeviceId) REFERENCES sec.UserDevice (Id),
    CONSTRAINT UQ_sec_UserSession_Sid UNIQUE (SessionId),
    CONSTRAINT CK_sec_UserSession_Auth CHECK (AuthMethod IN (N'PASSWORD', N'QR', N'PASSKEY'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_UserSession_User' AND object_id = OBJECT_ID(N'sec.UserSession'))
    CREATE NONCLUSTERED INDEX IX_sec_UserSession_User ON sec.UserSession (UserId, RevokedAt, LastSeenAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_UserSession_Device' AND object_id = OBJECT_ID(N'sec.UserSession'))
    CREATE NONCLUSTERED INDEX IX_sec_UserSession_Device ON sec.UserSession (DeviceId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_UserDevice_Tenant' AND object_id = OBJECT_ID(N'sec.UserDevice'))
    CREATE NONCLUSTERED INDEX IX_sec_UserDevice_Tenant ON sec.UserDevice (TenantId, UserId);
GO

-- ---------------------------------------------------------------- MFA: TOTP (encrypted seed, last accepted step against replay), recovery codes, passkeys
IF OBJECT_ID(N'sec.UserMfa', N'U') IS NULL
CREATE TABLE sec.UserMfa (
    UserId bigint NOT NULL CONSTRAINT PK_sec_UserMfa PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    TotpSecretEnc nvarchar(400) NULL,
    TotpEnabledAt datetime2(3) NULL,
    TotpPendingEnc nvarchar(400) NULL,        -- set-up in progress; becomes TotpSecretEnc only after a valid code
    TotpPendingAt datetime2(3) NULL,
    TotpLastStep bigint NULL,
    EmailOtpEnabled bit NOT NULL CONSTRAINT DF_sec_UserMfa_Email DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserMfa_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_UserMfa_UpdatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_UserMfa_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_UserMfa_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT CK_sec_UserMfa_Totp CHECK (TotpEnabledAt IS NULL OR TotpSecretEnc IS NOT NULL)
);
GO
IF OBJECT_ID(N'sec.RecoveryCode', N'U') IS NULL
CREATE TABLE sec.RecoveryCode (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_RecoveryCode PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    UserId bigint NOT NULL,
    BatchId uniqueidentifier NOT NULL,
    CodeHash char(64) NOT NULL,
    UsedAt datetime2(3) NULL,
    RevokedAt datetime2(3) NULL,              -- a new batch revokes the previous one
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_RecoveryCode_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_RecoveryCode_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_RecoveryCode_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id)
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_RecoveryCode_User' AND object_id = OBJECT_ID(N'sec.RecoveryCode'))
    CREATE NONCLUSTERED INDEX IX_sec_RecoveryCode_User ON sec.RecoveryCode (UserId, RevokedAt, UsedAt);
GO
IF OBJECT_ID(N'sec.Passkey', N'U') IS NULL
CREATE TABLE sec.Passkey (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_Passkey PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    UserId bigint NOT NULL,
    CredentialId varbinary(512) NOT NULL,
    PublicKey varbinary(1024) NOT NULL,       -- COSE public key; the private key never leaves the authenticator
    Algorithm int NOT NULL,                   -- COSE alg: -7 ES256 · -257 RS256
    SignCount bigint NOT NULL CONSTRAINT DF_sec_Passkey_SignCount DEFAULT (0),
    Aaguid uniqueidentifier NULL,
    Name nvarchar(100) NOT NULL,
    Transports nvarchar(200) NULL,
    UserVerified bit NOT NULL CONSTRAINT DF_sec_Passkey_UV DEFAULT (0),
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_Passkey_CreatedAt DEFAULT (sysutcdatetime()),
    LastUsedAt datetime2(3) NULL,
    RevokedAt datetime2(3) NULL,
    CONSTRAINT FK_sec_Passkey_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_Passkey_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT UQ_sec_Passkey_Credential UNIQUE (CredentialId),
    CONSTRAINT CK_sec_Passkey_Alg CHECK (Algorithm IN (-7, -257))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_Passkey_User' AND object_id = OBJECT_ID(N'sec.Passkey'))
    CREATE NONCLUSTERED INDEX IX_sec_Passkey_User ON sec.Passkey (UserId, RevokedAt);
GO

-- ---------------------------------------------------------------- short-lived challenges: MFA after password, e-mail OTP, step-up, WebAuthn, password reset
IF OBJECT_ID(N'sec.AuthChallenge', N'U') IS NULL
CREATE TABLE sec.AuthChallenge (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_AuthChallenge PRIMARY KEY CLUSTERED,
    TenantId bigint NULL,
    UserId bigint NULL,
    Purpose nvarchar(20) NOT NULL,            -- MFA_LOGIN · WEBAUTHN_REG · WEBAUTHN_AUTH · PASSWORD_RESET · EMAIL_VERIFY
    TokenHash char(64) NOT NULL,
    SessionId uniqueidentifier NULL,          -- WEBAUTHN_REG / EMAIL_VERIFY: bound to the session that asked
    OtpHash char(64) NULL,                    -- e-mail OTP (hash only)
    OtpExpiresAt datetime2(3) NULL,
    OtpSends int NOT NULL CONSTRAINT DF_sec_AuthChallenge_Sends DEFAULT (0),
    Attempts int NOT NULL CONSTRAINT DF_sec_AuthChallenge_Attempts DEFAULT (0),
    Payload nvarchar(2000) NULL,              -- non-secret context (WebAuthn challenge, login device info)
    IpAddress nvarchar(64) NULL,
    ExpiresAt datetime2(3) NOT NULL,
    ConsumedAt datetime2(3) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_AuthChallenge_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_AuthChallenge_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_AuthChallenge_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT UQ_sec_AuthChallenge_Token UNIQUE (TokenHash),
    CONSTRAINT CK_sec_AuthChallenge_Purpose CHECK (Purpose IN (N'MFA_LOGIN', N'WEBAUTHN_REG', N'WEBAUTHN_AUTH', N'PASSWORD_RESET', N'EMAIL_VERIFY'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_AuthChallenge_User' AND object_id = OBJECT_ID(N'sec.AuthChallenge'))
    CREATE NONCLUSTERED INDEX IX_sec_AuthChallenge_User ON sec.AuthChallenge (UserId, Purpose, CreatedAt DESC);
GO

-- ---------------------------------------------------------------- QR login: the QR holds only a one-time code (hash stored); the desktop polls with a
-- separate secret it never shows. No token ever travels in the QR or a URL.
IF OBJECT_ID(N'sec.QrLoginSession', N'U') IS NULL
CREATE TABLE sec.QrLoginSession (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_QrLoginSession PRIMARY KEY CLUSTERED,
    CodeHash char(64) NOT NULL,               -- in the QR
    PollHash char(64) NOT NULL,               -- desktop only
    MatchNumber tinyint NOT NULL,             -- number shown on the desktop; the phone must pick it (anti-phishing / blind approval)
    Status nvarchar(12) NOT NULL CONSTRAINT DF_sec_QrLogin_Status DEFAULT (N'PENDING'),  -- PENDING · SCANNED · APPROVED · REJECTED · EXPIRED · CONSUMED · CANCELLED
    TenantCode nvarchar(50) NULL,             -- optional hint typed on the desktop; the approving account decides the tenant
    RequestIp nvarchar(64) NULL,
    RequestUserAgent nvarchar(500) NULL,
    ScanCount int NOT NULL CONSTRAINT DF_sec_QrLogin_Scans DEFAULT (0),
    ScannedByUserId bigint NULL,
    ScannedAt datetime2(3) NULL,
    ApprovedByUserId bigint NULL,
    ApprovedTenantId bigint NULL,
    ApproverSessionId uniqueidentifier NULL,
    ApprovedAt datetime2(3) NULL,
    RejectedAt datetime2(3) NULL,
    ConsumedAt datetime2(3) NULL,
    IssuedSessionId uniqueidentifier NULL,
    ExpiresAt datetime2(3) NOT NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_QrLogin_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_QrLogin_UpdatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_QrLogin_Scanner FOREIGN KEY (ScannedByUserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_sec_QrLogin_Approver FOREIGN KEY (ApprovedByUserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_sec_QrLogin_Tenant FOREIGN KEY (ApprovedTenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT UQ_sec_QrLogin_Code UNIQUE (CodeHash),
    CONSTRAINT UQ_sec_QrLogin_Poll UNIQUE (PollHash),
    CONSTRAINT CK_sec_QrLogin_Status CHECK (Status IN (N'PENDING', N'SCANNED', N'APPROVED', N'REJECTED', N'EXPIRED', N'CONSUMED', N'CANCELLED')),
    CONSTRAINT CK_sec_QrLogin_Approved CHECK (Status NOT IN (N'APPROVED', N'CONSUMED') OR (ApprovedByUserId IS NOT NULL AND ApprovedTenantId IS NOT NULL))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_QrLogin_Scanner' AND object_id = OBJECT_ID(N'sec.QrLoginSession'))
    CREATE NONCLUSTERED INDEX IX_sec_QrLogin_Scanner ON sec.QrLoginSession (ScannedByUserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_QrLogin_Approver' AND object_id = OBJECT_ID(N'sec.QrLoginSession'))
    CREATE NONCLUSTERED INDEX IX_sec_QrLogin_Approver ON sec.QrLoginSession (ApprovedByUserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_QrLogin_Tenant' AND object_id = OBJECT_ID(N'sec.QrLoginSession'))
    CREATE NONCLUSTERED INDEX IX_sec_QrLogin_Tenant ON sec.QrLoginSession (ApprovedTenantId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_QrLogin_Ip' AND object_id = OBJECT_ID(N'sec.QrLoginSession'))
    CREATE NONCLUSTERED INDEX IX_sec_QrLogin_Ip ON sec.QrLoginSession (RequestIp, CreatedAt DESC);
GO

-- ---------------------------------------------------------------- security events (no passwords, OTPs, tokens or secrets – ever) and alerts
IF OBJECT_ID(N'sec.SecurityEvent', N'U') IS NULL
CREATE TABLE sec.SecurityEvent (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_SecurityEvent PRIMARY KEY CLUSTERED,
    EventId uniqueidentifier NOT NULL CONSTRAINT DF_sec_SecurityEvent_EventId DEFAULT (NEWID()),
    TenantId bigint NULL,                     -- NULL: could not be tied to a tenant (unknown tenant code, anonymous probe)
    UserId bigint NULL,
    EventType nvarchar(40) NOT NULL,
    Result nvarchar(10) NOT NULL,             -- SUCCESS · FAILURE · BLOCKED
    RiskLevel nvarchar(10) NOT NULL,          -- INFO · LOW · MEDIUM · HIGH · CRITICAL
    IpAddress nvarchar(64) NULL,
    UserAgent nvarchar(500) NULL,
    DeviceId bigint NULL,
    SessionId uniqueidentifier NULL,
    Resource nvarchar(300) NULL,
    Detail nvarchar(1000) NULL,
    CorrelationId nvarchar(64) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_SecurityEvent_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_SecurityEvent_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_SecurityEvent_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT CK_sec_SecurityEvent_Result CHECK (Result IN (N'SUCCESS', N'FAILURE', N'BLOCKED')),
    CONSTRAINT CK_sec_SecurityEvent_Risk CHECK (RiskLevel IN (N'INFO', N'LOW', N'MEDIUM', N'HIGH', N'CRITICAL'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityEvent_Tenant' AND object_id = OBJECT_ID(N'sec.SecurityEvent'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityEvent_Tenant ON sec.SecurityEvent (TenantId, CreatedAt DESC) INCLUDE (EventType, Result, RiskLevel, UserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityEvent_User' AND object_id = OBJECT_ID(N'sec.SecurityEvent'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityEvent_User ON sec.SecurityEvent (UserId, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityEvent_Ip' AND object_id = OBJECT_ID(N'sec.SecurityEvent'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityEvent_Ip ON sec.SecurityEvent (IpAddress, CreatedAt DESC);
GO
IF OBJECT_ID(N'sec.SecurityAlert', N'U') IS NULL
CREATE TABLE sec.SecurityAlert (
    Id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_sec_SecurityAlert PRIMARY KEY CLUSTERED,
    TenantId bigint NOT NULL,
    UserId bigint NULL,                       -- the account concerned
    AlertType nvarchar(40) NOT NULL,
    Severity nvarchar(10) NOT NULL,
    Title nvarchar(300) NOT NULL,
    Detail nvarchar(1000) NULL,
    EventId bigint NULL,
    DedupKey nvarchar(200) NOT NULL,          -- one open alert per key (no alert storms)
    Status nvarchar(12) NOT NULL CONSTRAINT DF_sec_SecurityAlert_Status DEFAULT (N'OPEN'),   -- OPEN · ACKNOWLEDGED · RESOLVED
    HandledBy bigint NULL,
    HandledAt datetime2(3) NULL,
    Note nvarchar(1000) NULL,
    CreatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_SecurityAlert_CreatedAt DEFAULT (sysutcdatetime()),
    UpdatedAt datetime2(3) NOT NULL CONSTRAINT DF_sec_SecurityAlert_UpdatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT FK_sec_SecurityAlert_Tenant FOREIGN KEY (TenantId) REFERENCES core.Tenant (Id),
    CONSTRAINT FK_sec_SecurityAlert_User FOREIGN KEY (UserId) REFERENCES core.AppUser (Id),
    CONSTRAINT FK_sec_SecurityAlert_Event FOREIGN KEY (EventId) REFERENCES sec.SecurityEvent (Id),
    CONSTRAINT FK_sec_SecurityAlert_Handler FOREIGN KEY (HandledBy) REFERENCES core.AppUser (Id),
    CONSTRAINT CK_sec_SecurityAlert_Severity CHECK (Severity IN (N'LOW', N'MEDIUM', N'HIGH', N'CRITICAL')),
    CONSTRAINT CK_sec_SecurityAlert_Status CHECK (Status IN (N'OPEN', N'ACKNOWLEDGED', N'RESOLVED'))
);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityAlert_Tenant' AND object_id = OBJECT_ID(N'sec.SecurityAlert'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityAlert_Tenant ON sec.SecurityAlert (TenantId, Status, CreatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_sec_SecurityAlert_Open' AND object_id = OBJECT_ID(N'sec.SecurityAlert'))
    CREATE UNIQUE NONCLUSTERED INDEX UX_sec_SecurityAlert_Open ON sec.SecurityAlert (TenantId, DedupKey) WHERE Status = N'OPEN';
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityAlert_User' AND object_id = OBJECT_ID(N'sec.SecurityAlert'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityAlert_User ON sec.SecurityAlert (UserId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityAlert_Event' AND object_id = OBJECT_ID(N'sec.SecurityAlert'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityAlert_Event ON sec.SecurityAlert (EventId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sec_SecurityAlert_Handler' AND object_id = OBJECT_ID(N'sec.SecurityAlert'))
    CREATE NONCLUSTERED INDEX IX_sec_SecurityAlert_Handler ON sec.SecurityAlert (HandledBy);
GO
