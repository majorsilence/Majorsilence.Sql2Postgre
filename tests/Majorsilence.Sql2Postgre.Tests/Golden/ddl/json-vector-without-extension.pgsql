-- sql2pg: phase Tables

-- sql2pg:object Table public.doc status=ConvertedWithWarnings
CREATE TABLE public.doc (
    id integer NOT NULL,
    body jsonb,
    embedding real[]
);

-- sql2pg: phase Constraints

-- sql2pg:object Constraint public.doc.doc_pkey status=Converted
ALTER TABLE public.doc ADD CONSTRAINT doc_pkey PRIMARY KEY (id);
