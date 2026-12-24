
SET STATISTICS IO ON;

CREATE NONCLUSTERED INDEX IX_Student_Name
ON Students(Name);

--BEFORE ADDING INCLUDE

SELECT name, age
FROM Students
where name='Student 6722';

--logical reads 5

DROP INDEX IX_Student_Name ON Students;

CREATE NONCLUSTERED INDEX IX_Student_Name
ON Students(Name)
INCLUDE(Age);

--AFTER ADDING INCLUDE

SELECT name, age
FROM Students
where name='Student 6722';

-- logical reads 3