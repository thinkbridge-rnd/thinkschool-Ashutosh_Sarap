use EmployeePracticeDB;

--Session 1

select * 
from Employees;

--Dirty read

select * 
from Employees
where EmpId=1;

--Result 
--EmpId		EmpName			Salary	DeptId
-- 1		Rahul Sharma	65000.00	1


BEGIN TRANSACTION
UPDATE Employees
SET Salary=90000
WHERE EmpId=1;

--Session 1

--Non-Repeatable Read 

SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

--BEFORE UPDATE IN SESSION 2

SELECT EmpId, EmpName, Salary
FROM Employees
WHERE EmpId = 2;

--result 
--EmpId		EmpName		Salary	
--2			Priya Patel	100000.00	

--AFTER UPDATE IN SESSION 2

SELECT EmpId, EmpName, Salary
FROM Employees
WHERE EmpId = 2;

--Result
--EmpId		EmpName			Salary
--2			Priya Patel		120000.00


-- lowest isolation level that prevents non-repeatable read 
SET TRANSACTION ISOLATION LEVEL REPEATABLE READ;

BEGIN TRANSACTION;

SELECT EmpId, EmpName, Salary
FROM Employees
WHERE EmpId = 2;

COMMIT TRANSACTION;

--After the above select query is committed the update query in session 2 gets executed

SELECT EmpId, EmpName, Salary
FROM Employees
WHERE EmpId = 2;

--Result 
--EmpId	EmpName		Salary
--2		Priya Patel	150000.00



--Session 1

--Phantom read

BEGIN TRANSACTION;

SELECT *
FROM Employees
WHERE Salary > 70000;

--Result

--EmpId	EmpName			Salary	DeptId
--1		Rahul Sharma	100000.00	1
--2		Priya Patel		150000.00	1
--3		Amit Verma		75000.00	1
--7		Vikram Singh	80000.00	3
--13	Rohan Das		72000.00	5

--Result After inserting row in the table via session 2 even though the query was not committed in session 1 
--EmpId	EmpName			Salary	DeptId
--1		Rahul Sharma	100000.00	1
--2		Priya Patel		150000.00	1
--3		Amit Verma		75000.00	1
--7		Vikram Singh	80000.00	3
--13	Rohan Das		72000.00	5
--16	Aditya Sharma	85000.00	1

COMMIT TRANSACTION;

--lowest isolation level that prevents phantom read 
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;

BEGIN TRANSACTION;

SELECT *
FROM Employees
WHERE Salary > 70000;

--Result 

--EmpId	EmpName			Salary	DeptId
--1		Rahul Sharma	100000.00	1
--2		Priya Patel		150000.00	1
--3		Amit Verma		75000.00	1
--7		Vikram Singh	80000.00	3
--13	Rohan Das		72000.00	5
--16	Aditya Sharma	85000.00	1

--In session 1
COMMIT TRANSACTION;

SELECT *
FROM Employees
WHERE Salary > 70000;

--Result after the new row is inserted from sesssion 2 after the sommit in session 1


--EmpId	EmpName			Salary	DeptId
--1		Rahul Sharma	100000.00	1
--2		Priya Patel		150000.00	1
--3		Amit Verma		75000.00	1
--7		Vikram Singh	80000.00	3
--13	Rohan Das		72000.00	5
--16	Aditya Sharma	85000.00	1
--17	Rohit Sharma	90000.00	1