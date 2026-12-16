use EmployeePracticeDB;

--Session 2

--Dirty read

SET TRANSACTION ISOLATION LEVEL READ UNCOMMITTED;

SELECT *
FROM Employees
WHERE EmpId = 1;

--Result 
--EmpId		EmpName			Salary	DeptId
--1			Rahul Sharma	90000.00	1

--Although the transaction is yet to be commited in session 1 the query in session 2 still shows uncommitted result

-- lowest isolation level that prevents dirty read 
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;

--The following select query wont execute and will indicate 'Executing query' since session 1 transaction has not commited yet and 
--has an exclusive lock on that certain row, the following query will only work when the transaction in the session 1 is commited

SELECT *
FROM Employees
WHERE EmpId = 1;

--Session 2 

--Non-Repeatable Read

BEGIN TRANSACTION
UPDATE Employees
SET Salary = 120000
WHERE EmpId = 2
COMMIT TRANSACTION; 


--After setting SET TRANSACTION ISOLATION LEVEL REPEATABLE READ; in session 1

UPDATE Employees
SET Salary = 150000
WHERE EmpId = 2;

--The above update query wont execute since in session 1 the select query is still reading the respective row and has not committed yet
--Session 1 holds a shared lock hence the above update query wont execute until the query in session 1 is committed



--Session 2

--Phantom read

--Insession 2
--Inserting 1 row in the table while the query is still executing in session 1 and is yet to be committed

INSERT INTO Employees (EmpName, Salary, DeptId)
VALUES ('Aditya Sharma', 85000, 1);

--In session 2
--After executing SET TRANSACTION ISOLATION LEVEL SERIALIZABLE; in session 1 trying to execute an insert query

INSERT INTO Employees (EmpName, Salary, DeptId)
VALUES ('Rohit Sharma', 90000, 1);

--The above insert query remains blocked since in session 1 the select query is yet to be committed
--Session 1 is using using SERIALIZABLE and is holding a key-range lock 
--The above insert query executes when the select query in session 1 is committed