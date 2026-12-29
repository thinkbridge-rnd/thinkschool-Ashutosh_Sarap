
CREATE TABLE Students
(
    StudentId INT NOT NULL,
    Name VARCHAR(100) NOT NULL,
    DeptId INT NOT NULL,
    Age INT NOT NULL
);

select top 100 * from Students;

INSERT INTO Students (StudentId, Name, DeptId, Age)
SELECT StudentId, Name, DeptId, Age
FROM Student;

SET STATISTICS IO ON;

--BEFORE ADDING INDEXES

SELECT *
FROM Students
WHERE StudentId = 50000;

--Result : 
-- Table 'Students'. Scan count 1, logical reads 469, physical reads 0, page server reads 0, read-ahead reads 0, 
--page server read-ahead reads 0, lob logical reads 0, lob physical reads 0, lob page server reads 0, lob read-ahead reads 0, 
--lob page server read-ahead reads 0.


SELECT StudentId, Name
FROM Student
WHERE Name = 'Student 1000';

--RESULT
--Table 'Student'. Scan count 1, logical reads 3, physical reads 1, page server reads 0, read-ahead reads 0, page server read-ahead reads 0,
--lob logical reads 0, lob physical reads 0, lob page server reads 0, lob read-ahead reads 0, lob page server read-ahead reads 0.

SELECT StudentId, Name
FROM Student
WHERE Age = 22;

--RESULT
--Table 'Student'. Scan count 1, logical reads 471, physical reads 0, page server reads 0, read-ahead reads 0, page server read-ahead reads 0,
--lob logical reads 0, lob physical reads 0, lob page server reads 0, lob read-ahead reads 0, lob page server read-ahead reads 0.

--ADDING CLUSTERED INDEX ON StudentID
CREATE CLUSTERED INDEX IX_StudentId
ON Students(StudentId);

--ADDING NON-CLUSTERED INDEX ON Name and Age
CREATE NONCLUSTERED INDEX IX_Student_Name
ON Students(Name);

CREATE NONCLUSTERED INDEX IX_Student_Age
ON Students(Age);

DROP INDEX IX_Student_Age ON Students;

EXEC sp_helpindex 'Students';


--AFTER ADDING INDEXES

SELECT *
FROM Students
WHERE StudentId = 50000;

--Result : 
-- Table 'Students'. Scan count 1, logical reads 2, physical reads 2, page server reads 0, read-ahead reads 0, page server read-ahead reads 0,
--lob logical reads 0, lob physical reads 0, lob page server reads 0, lob read-ahead reads 0, lob page server read-ahead reads 0.


SELECT StudentId, Name
FROM Student
WHERE Name = 'Student 1000';

--RESULT
--Table 'Student'. Scan count 1, logical reads 3, physical reads 3, page server reads 0, read-ahead reads 0, page server read-ahead reads 0, 
--lob logical reads 0, lob physical reads 0, lob page server reads 0, lob read-ahead reads 0, lob page server read-ahead reads 0.


SELECT StudentId, Name
FROM Student
WHERE Age = 22; 

--RESULT
--Table 'Student'. Scan count 1, logical reads 471, physical reads 1, page server reads 0, read-ahead reads 469, page server read-ahead reads 0, 
--lob logical reads 0, lob physical reads 0, lob page server reads 0, lob read-ahead reads 0, lob page server read-ahead reads 0.


