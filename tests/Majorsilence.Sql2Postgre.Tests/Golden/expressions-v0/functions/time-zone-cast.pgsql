CAST(mssql_compat.at_time_zone(mssql_compat.at_time_zone(d, 'UTC'), 'Central Standard Time') AT TIME ZONE mssql_compat.time_zone('Central Standard Time') AS timestamp(3))
