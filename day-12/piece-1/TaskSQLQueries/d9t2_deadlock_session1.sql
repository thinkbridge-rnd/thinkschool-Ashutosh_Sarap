
BEGIN TRANSACTION;

-- Lock Employee 1
UPDATE Employees
SET Salary = 110000
WHERE EmpId = 1;

-- Wait for Session 2
WAITFOR DELAY '00:00:10';

-- Request Department 1 lock
UPDATE Departments
SET DeptName = 'Engineering Updated'
WHERE DeptId = 1;

COMMIT TRANSACTION;

--Fix 
--Session 1

BEGIN TRANSACTION;

-- First: Lock Employee
UPDATE Employees
SET Salary = 110000
WHERE EmpId = 1;

WAITFOR DELAY '00:00:10';

-- Second: Lock Department
UPDATE Departments
SET DeptName = 'Engineering Updated'
WHERE DeptId = 1;

COMMIT TRANSACTION;

--Fix

BEGIN TRANSACTION;

-- First: Lock Employee
UPDATE Employees
SET Salary = 110000
WHERE EmpId = 1;

WAITFOR DELAY '00:00:10';

-- Second: Lock Department
UPDATE Departments
SET DeptName = 'Engineering Updated'
WHERE DeptId = 1;

COMMIT TRANSACTION;