-- The new system's membership tables, as its database defines them. Exchange reads them from the
-- database itself; this file creates them for the worked example and its tests.
CREATE TABLE people (
    id            uniqueidentifier NOT NULL PRIMARY KEY,
    club_id       int              NOT NULL,
    member_number nvarchar(10)     NOT NULL UNIQUE,
    first_name    nvarchar(50)     NOT NULL,
    last_name     nvarchar(50)     NOT NULL,
    date_of_birth date             NOT NULL,
    email         nvarchar(200)    NULL,
    phone         nvarchar(30)     NULL,
    source_system nvarchar(20)     NOT NULL,
    source_key    nvarchar(20)     NOT NULL,
    created_at    datetime2        NOT NULL DEFAULT SYSUTCDATETIME());
CREATE TABLE memberships (
    id        int IDENTITY PRIMARY KEY,
    person_id uniqueidentifier NOT NULL UNIQUE REFERENCES people(id),
    grade     nvarchar(20)     NOT NULL,
    joined_on date             NOT NULL,
    status    nvarchar(20)     NOT NULL);
CREATE TABLE addresses (
    id        int IDENTITY PRIMARY KEY,
    person_id uniqueidentifier NOT NULL UNIQUE REFERENCES people(id),
    line1     nvarchar(100)    NOT NULL,
    town      nvarchar(50)     NOT NULL,
    postcode  nvarchar(10)     NOT NULL);
CREATE TABLE payments (
    id             int IDENTITY PRIMARY KEY,
    person_id      uniqueidentifier NOT NULL REFERENCES people(id),
    receipt_number nvarchar(10)     NOT NULL UNIQUE,
    paid_on        date             NOT NULL,
    amount         decimal(10,2)    NOT NULL,
    method         nvarchar(20)     NOT NULL);
