-- The new juggling licensing service's tables for licence holders: what the agent maps onto.
CREATE TABLE licence_holder (
    id              uniqueidentifier NOT NULL PRIMARY KEY,
    office_code     nvarchar(10)     NOT NULL,
    holder_ref      nvarchar(12)     NOT NULL UNIQUE,
    licence_number  char(9)          NULL,
    title           nvarchar(10)     NULL,
    first_names     nvarchar(100)    NOT NULL,
    surname         nvarchar(100)    NOT NULL,
    discipline      nvarchar(10)     NOT NULL CHECK (discipline IN ('Balls', 'Clubs', 'Rings', 'Diabolo', 'Unknown')),
    date_of_birth   date             NOT NULL,
    first_licensed  date             NOT NULL,
    status          nvarchar(20)     NOT NULL CHECK (status IN ('Active', 'Lapsed', 'Suspended')),
    status_since    date             NOT NULL,
    email           nvarchar(200)    NULL,
    created_at      datetime2        NOT NULL DEFAULT SYSUTCDATETIME());

CREATE TABLE holder_address (
    id              int              IDENTITY(1,1) PRIMARY KEY,
    holder_id       uniqueidentifier NOT NULL UNIQUE REFERENCES licence_holder(id),
    line_1          nvarchar(100)    NOT NULL,
    line_2          nvarchar(100)    NULL,
    line_3          nvarchar(100)    NULL,
    town            nvarchar(60)     NOT NULL,
    county          nvarchar(60)     NULL,
    postcode        nvarchar(8)      NOT NULL);

CREATE TABLE skill_assessment (
    id              int              IDENTITY(1,1) PRIMARY KEY,
    holder_id       uniqueidentifier NOT NULL REFERENCES licence_holder(id),
    assessed_on     date             NOT NULL,
    props           nvarchar(30)     NOT NULL,
    longest_run     int              NOT NULL,
    legacy_ref      nvarchar(40)     NOT NULL UNIQUE);

CREATE TABLE fee_payment (
    id              int              IDENTITY(1,1) PRIMARY KEY,
    holder_id       uniqueidentifier NOT NULL REFERENCES licence_holder(id),
    paid_on         date             NOT NULL,
    licence_fee     decimal(8,2)     NOT NULL,
    late_fee        decimal(8,2)     NOT NULL,
    legacy_ref      nvarchar(20)     NOT NULL UNIQUE);
