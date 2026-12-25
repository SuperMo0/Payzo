-- Creates the three database users. Runs once, when the database is first created, for the
-- local stack and for the server tests. The passwords are for this computer only.
--
--   payzo_owner   owns the tables and runs the migrations
--   payzo_app     is what the server signs in as: it can only do what a migration grants it
--   payzo_worker  is what the background worker signs in as, and has rights of its own in the same way
--
-- A database from before one of these users has to be made anew: docker compose down --volumes

create role payzo_owner login password 'local-only-owner';
create role payzo_app login password 'local-only-app';
create role payzo_worker login password 'local-only-worker';

create database payzo owner payzo_owner;
revoke all on database payzo from public;
grant connect on database payzo to payzo_app, payzo_worker;

\connect payzo
revoke all on schema public from public;

-- The test bank is a stranger to Payzo, with databases and users of its own. They are in the same PostgreSQL only to
-- save memory on this computer: neither side can sign in to the other's.
--
--   test_bank_gateway  owns the gateway's database, and may do a little in the core system's
--   test_bank_core     owns the database of the pretend core system

create role test_bank_gateway login password 'local-only-gateway';
create role test_bank_core login password 'local-only-core';

create database test_bank_gateway owner test_bank_gateway;
revoke all on database test_bank_gateway from public;

create database test_bank_core owner test_bank_core;
revoke all on database test_bank_core from public;
grant connect on database test_bank_core to test_bank_gateway;
