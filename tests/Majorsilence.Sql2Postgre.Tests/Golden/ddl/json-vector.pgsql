-- sql2pg: phase Schemas

-- sql2pg:object Extension vector status=Converted
CREATE EXTENSION IF NOT EXISTS vector;

-- sql2pg: phase Tables

-- sql2pg:object Table public.doc status=Converted
CREATE TABLE public.doc (
    id integer NOT NULL,
    body jsonb NOT NULL,
    embedding vector(3),
    half vector(2)
);

-- sql2pg: phase Code
SET check_function_bodies = off;

-- sql2pg:object Procedure public.put status=Converted
CREATE FUNCTION public.put(id integer, body jsonb, v vector(3))
RETURNS TABLE (a varchar(4000), txt text, d double precision)
LANGUAGE plpgsql
VOLATILE
AS $$
#variable_conflict use_column
DECLARE
    v_j jsonb;
BEGIN
    v_j := put.body;
    INSERT INTO public.doc (id, body, embedding)
    VALUES (put.id, v_j, put.v);
    RETURN QUERY SELECT CAST(CAST(body AS json) #>> '{a}' AS varchar) AS a, CAST(CAST(body AS text) AS text) AS txt, CAST(embedding <=> put.v AS double precision) AS d
        FROM public.doc
        WHERE id = put.id;
END;
$$;

-- sql2pg: phase Constraints

-- sql2pg:object Constraint public.doc.doc_pkey status=Converted
ALTER TABLE public.doc ADD CONSTRAINT doc_pkey PRIMARY KEY (id);
