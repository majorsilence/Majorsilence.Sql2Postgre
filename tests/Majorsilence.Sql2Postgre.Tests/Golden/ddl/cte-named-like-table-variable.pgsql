-- sql2pg: phase Tables

-- sql2pg:object Table public.line status=Converted
CREATE TABLE public.line (
    stockitemid integer NOT NULL,
    picked integer
);

-- sql2pg: phase Code
SET check_function_bodies = off;

-- sql2pg:object Procedure public.allocate status=Converted
CREATE FUNCTION public.allocate()
RETURNS TABLE (q integer)
LANGUAGE plpgsql
VOLATILE
AS $$
#variable_conflict use_column
BEGIN
    DROP TABLE IF EXISTS tv_allocate_allocated;
    CREATE TEMP TABLE tv_allocate_allocated (
        stockitemid integer NOT NULL,
        quantity integer
    );
    ALTER TABLE tv_allocate_allocated ADD CONSTRAINT tv_allocate_allocated_pkey PRIMARY KEY (stockitemid);
    WITH allocated AS (SELECT stockitemid, sum(picked) AS total FROM public.line GROUP BY stockitemid)
    INSERT INTO tv_allocate_allocated (stockitemid, quantity)
    SELECT a.stockitemid, a.total
    FROM allocated AS a;
    MERGE INTO tv_allocate_allocated AS t
    USING (VALUES (1, 5)) AS s (stockitemid, quantity)
    ON t.stockitemid = s.stockitemid
    WHEN MATCHED THEN UPDATE SET quantity = t.quantity + s.quantity
    WHEN NOT MATCHED THEN INSERT (stockitemid, quantity) VALUES (s.stockitemid, s.quantity);
    RETURN QUERY SELECT CAST(COALESCE((SELECT quantity FROM tv_allocate_allocated AS x WHERE x.stockitemid = 1), 0) AS integer) AS q;
    DROP TABLE IF EXISTS tv_allocate_allocated;
END;
$$;
