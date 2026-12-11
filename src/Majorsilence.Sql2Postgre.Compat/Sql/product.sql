-- PRODUCT(x) (SQL Server 2025): the product of the non-NULL values, or NULL when there are none.
-- One overload per result type: integer for tinyint, smallint and int, bigint, numeric for
-- decimal and money (the caller casts the result to SQL Server's decimal(38, 6)), and double
-- precision for float and real. An integer overflow is an error, as SQL Server's (8115) is.
CREATE OR REPLACE AGGREGATE {schema}.product(integer) (SFUNC = int4mul, STYPE = integer, COMBINEFUNC = int4mul, PARALLEL = SAFE);
CREATE OR REPLACE AGGREGATE {schema}.product(bigint) (SFUNC = int8mul, STYPE = bigint, COMBINEFUNC = int8mul, PARALLEL = SAFE);
CREATE OR REPLACE AGGREGATE {schema}.product(numeric) (SFUNC = numeric_mul, STYPE = numeric, COMBINEFUNC = numeric_mul, PARALLEL = SAFE);
CREATE OR REPLACE AGGREGATE {schema}.product(double precision) (SFUNC = float8mul, STYPE = double precision, COMBINEFUNC = float8mul, PARALLEL = SAFE);
