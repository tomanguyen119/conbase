SET NOCOUNT ON;
SELECT (
 SELECT s.name AS [schema], t.name AS [table], t.object_id AS id,
   (SELECT COUNT(*) FROM sys.partitions p WHERE p.object_id=t.object_id AND p.index_id IN (0,1)) AS parts,
   (SELECT SUM(p.rows) FROM sys.partitions p WHERE p.object_id=t.object_id AND p.index_id IN (0,1)) AS [rows],
   (SELECT c.name, c.column_id AS ord, ty.name AS type, c.max_length AS len, c.precision AS prec, c.scale, c.is_nullable AS nullable,
           c.is_identity AS ident, c.is_computed AS computed, CASE WHEN dc.object_id IS NULL THEN 0 ELSE 1 END AS hasdef, dc.definition AS def
      FROM sys.columns c JOIN sys.types ty ON ty.user_type_id=c.user_type_id
      LEFT JOIN sys.default_constraints dc ON dc.object_id=c.default_object_id
      WHERE c.object_id=t.object_id ORDER BY c.column_id FOR JSON PATH, INCLUDE_NULL_VALUES) AS cols,
   (SELECT fk.name, rs.name AS rschema, rt.name AS rtable,
       (SELECT pc.name AS col, rc.name AS rcol FROM sys.foreign_key_columns fkc
          JOIN sys.columns pc ON pc.object_id=fkc.parent_object_id AND pc.column_id=fkc.parent_column_id
          JOIN sys.columns rc ON rc.object_id=fkc.referenced_object_id AND rc.column_id=fkc.referenced_column_id
         WHERE fkc.constraint_object_id=fk.object_id ORDER BY fkc.constraint_column_id FOR JSON PATH) AS cols
      FROM sys.foreign_keys fk JOIN sys.tables rt ON rt.object_id=fk.referenced_object_id JOIN sys.schemas rs ON rs.schema_id=rt.schema_id
      WHERE fk.parent_object_id=t.object_id FOR JSON PATH) AS fks,
   (SELECT cc.name, cc.definition FROM sys.check_constraints cc WHERE cc.parent_object_id=t.object_id FOR JSON PATH) AS checks,
   (SELECT i.name, i.is_primary_key AS pk, i.filter_definition AS filter,
       (SELECT c.name FROM sys.index_columns ic JOIN sys.columns c ON c.object_id=ic.object_id AND c.column_id=ic.column_id
         WHERE ic.object_id=i.object_id AND ic.index_id=i.index_id AND ic.is_included_column=0 ORDER BY ic.key_ordinal FOR JSON PATH) AS cols
      FROM sys.indexes i WHERE i.object_id=t.object_id AND i.is_unique=1 FOR JSON PATH) AS uniques,
   (SELECT tr.name, OBJECT_DEFINITION(tr.object_id) AS def FROM sys.triggers tr WHERE tr.parent_id=t.object_id FOR JSON PATH) AS triggers
 FROM sys.tables t JOIN sys.schemas s ON s.schema_id=t.schema_id
 ORDER BY s.name, t.name FOR JSON PATH) AS j;
