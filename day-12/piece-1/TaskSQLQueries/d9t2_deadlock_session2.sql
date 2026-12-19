--Session 2
BEGIN TRANSACTION;

-- Lock Department 1
UPDATE Departments
SET DeptName = 'Engineering Modified'
WHERE DeptId = 1;

-- Wait for Session 1
WAITFOR DELAY '00:00:10';

-- Request Employee 1 lock
UPDATE Employees
SET Salary = 120000
WHERE EmpId = 1;

COMMIT TRANSACTION;

--Fix
--Session 2
BEGIN TRANSACTION;

-- First: Lock Employee
UPDATE Employees
SET Salary = 120000
WHERE EmpId = 1;

WAITFOR DELAY '00:00:10';

-- Second: Lock Department
UPDATE Departments
SET DeptName = 'Engineering Modified'
WHERE DeptId = 1;

COMMIT TRANSACTION;

select * 
from Employees
where EmpId = 1;


