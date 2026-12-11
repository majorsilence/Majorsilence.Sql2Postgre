-- sql2pg: phase Schemas

-- sql2pg:object Extension vector status=Converted
CREATE EXTENSION IF NOT EXISTS vector;

-- sql2pg: phase Tables

-- sql2pg:object Table public.doc status=Converted
CREATE TABLE public.doc (
    id integer NOT NULL,
    body jsonb NOT NULL,
    embedding vector(3)
);

-- sql2pg: phase Code
SET check_function_bodies = off;

-- sql2pg:object Procedure public.near status=Manual
CREATE PROCEDURE public.near(v vector(3), INOUT result_set refcursor DEFAULT NULL)
LANGUAGE plpgsql
AS $$
#variable_conflict use_column
BEGIN
    /* sql2pg:untranslated S2P3060
    SELECT t.id, s.distance FROM VECTOR_SEARCH(TABLE = dbo.doc AS t, COLUMN = embedding, SIMILAR_TO = @v, METRIC = 'cosine', TOP_N = 2) AS s;
    */
END;
$$;

-- sql2pg: phase Indexes

-- sql2pg:object Index public.ix_doc_all status=Converted
CREATE INDEX ix_doc_all ON public.doc USING gin (body);

-- sql2pg:object Index public.ix_doc_body status=Converted
CREATE INDEX ix_doc_body ON public.doc USING gin (body);

-- sql2pg:object Index public.ix_doc_vec status=Skipped
-- S2P2003: vector index ix_doc_vec on dbo.doc (a SQL Server 2025 preview feature) is not created: pgvector's nearest is an hnsw index (CREATE INDEX … USING hnsw (embedding vector_cosine_ops), or vector_l2_ops / vector_ip_ops for the euclidean and dot metrics); create it by hand with the metric VECTOR_SEARCH used.

-- sql2pg: phase Constraints

-- sql2pg:object Constraint public.doc.doc_pkey status=Converted
ALTER TABLE public.doc ADD CONSTRAINT doc_pkey PRIMARY KEY (id);
