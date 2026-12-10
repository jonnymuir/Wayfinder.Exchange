-- The new pensions administration system's tables for one scheme's members: what the agent maps onto.
CREATE TABLE member (
    id              uniqueidentifier NOT NULL PRIMARY KEY,
    scheme_code     nvarchar(10)     NOT NULL,
    member_ref      nvarchar(12)     NOT NULL UNIQUE,
    ni_number       char(9)          NULL,
    title           nvarchar(10)     NULL,
    first_names     nvarchar(100)    NOT NULL,
    surname         nvarchar(100)    NOT NULL,
    gender          char(1)          NOT NULL CHECK (gender IN ('M', 'F', 'X')),
    date_of_birth   date             NOT NULL,
    joined_scheme   date             NOT NULL,
    status          nvarchar(20)     NOT NULL CHECK (status IN ('Active', 'Deferred', 'Pensioner')),
    status_since    date             NOT NULL,
    email           nvarchar(200)    NULL,
    created_at      datetime2        NOT NULL DEFAULT SYSUTCDATETIME());

CREATE TABLE member_address (
    id              int              IDENTITY(1,1) PRIMARY KEY,
    member_id       uniqueidentifier NOT NULL UNIQUE REFERENCES member(id),
    line_1          nvarchar(100)    NOT NULL,
    line_2          nvarchar(100)    NULL,
    line_3          nvarchar(100)    NULL,
    town            nvarchar(60)     NOT NULL,
    county          nvarchar(60)     NULL,
    postcode        nvarchar(8)      NOT NULL);

CREATE TABLE salary_history (
    id                  int              IDENTITY(1,1) PRIMARY KEY,
    member_id           uniqueidentifier NOT NULL REFERENCES member(id),
    effective_from      date             NOT NULL,
    pensionable_salary  decimal(12,2)    NOT NULL,
    legacy_ref          nvarchar(40)     NOT NULL UNIQUE);

CREATE TABLE contribution (
    id                  int              IDENTITY(1,1) PRIMARY KEY,
    member_id           uniqueidentifier NOT NULL REFERENCES member(id),
    paid_on             date             NOT NULL,
    employee_amount     decimal(10,2)    NOT NULL,
    employer_amount     decimal(10,2)    NOT NULL,
    legacy_ref          nvarchar(20)     NOT NULL UNIQUE);
