CAST(o AT TIME ZONE 'UTC' + mssql_compat.offset_interval('-08:00') AS timestamp(0))
