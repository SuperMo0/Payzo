-- Creates the two database users. Runs once, when the database is first created, for the
-- local stack and for the server tests. The passwords are for this computer only.
--
--   payzo_owner  owns the tables and runs the migrations
--   payzo_app    is what the server signs in as: it can only do what a migration grants it

create role payzo_owner login password 'local-only-owner';
create role payzo_app login password 'local-only-app';

create database payzo owner payzo_owner;
revoke all on database payzo from public;
grant connect on database payzo to payzo_app;

\connect payzo
revoke all on schema public from public;
