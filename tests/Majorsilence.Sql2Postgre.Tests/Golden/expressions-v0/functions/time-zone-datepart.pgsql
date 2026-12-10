CAST(extract(hour FROM (mssql_compat.at_time_zone(o, 'India Standard Time') AT TIME ZONE mssql_compat.time_zone('India Standard Time'))) AS integer)
