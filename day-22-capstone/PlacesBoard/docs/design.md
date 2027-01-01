# Overview

PlacesBoard is a shared board where people recommend places to visit.

- A logged-in user adds a place with a name, city, note and average budget.
- Everyone can see all the places on one common page.
- Each budget is shown in rupees, US dollars and euros.
- Only the person who added a place can change or delete it.

**Example:** Asha adds "Baga Beach, Goa" with a budget of ₹5,000 per day. Ravi
sees it with the dollar and euro prices, but he cannot edit or delete it.

The app is built with ASP.NET Core minimal APIs. Exchange rates come from
Frankfurter, a free online service.

# Bounded Contexts

A bounded context is one area of the app with its own job and its own data.
We have three, and each one is a separate project (module).

| Context | What it does | Data it owns |
|---|---|---|
| **Places** | Adds, lists, updates and deletes places | Places |
| **Currency** | Gets exchange rates and saves them | Exchange rates |
| **Users** | Handles sign up and login | User accounts |

**How they work together**

- Places asks Currency for a rate through an interface called `IExchangeRates`.
  It does not know where the rate comes from.
- Places saves only the ID of the user who added the place.
- A module never reads or changes another module's tables.

# Core Aggregate

An aggregate is an object that protects its own rules. Ours is **`Place`**,
because the whole app is about places.

| Field | Meaning |
|---|---|
| Id | Unique ID of the place |
| Name | For example, "Baga Beach" |
| City | For example, "Goa" |
| Note | A short tip (optional) |
| AvgBudgetInr | Average budget in rupees, per person, per day |
| AddedByUserId | The user who added it (the owner) |
| AddedAt | When it was added |

**Rules**

1. A place must have a name and a city.
2. The budget must be more than zero.
3. Only the owner can update or delete the place.
4. The owner can never be changed.

These rules are checked on the server, inside `Place`. Hiding the delete button
is not enough, because someone could still call the API directly.

**Why we don't save dollar and euro prices:** rates change daily. We save only
the rupee amount and calculate the others when the page is shown, so one new
rate corrects every price.

# Async Flow

An async flow is work done in the background, so the user doesn't wait for it.
Ours keeps the exchange rates up to date.

```text
App starts, and the background job starts with it
        ↓
Job checks: are the saved rates older than 24 hours?
        ↓
No  → do nothing
Yes → get new rates from Frankfurter and save them
        ↓
Wait one hour, then check again
```

The job checks every hour but calls Frankfurter only about once a day.

| If this happens | The app does this |
|---|---|
| Frankfurter is down | Uses the last saved rates and tries again in an hour |
| No rates are saved yet | Shows the budget in rupees only |
| The app restarts | Keeps working, because the rates are in the database |

This is the only async flow, because adding, updating and deleting a place are
quick and need no background work. If we add notifications later, a
`PlaceAdded` event would be the starting point.

# Why a Modular Monolith

A modular monolith is one app divided into clear sections. It is like one house
with separate rooms. Microservices are like separate houses: each needs its own
upkeep.

**Why it suits this project**

- **Simple to run:** there is one app to start, test and deploy.
- **Fewer failures:** modules talk inside the app, not over a network.
- **Easy to change:** each module has one job, so changes stay in one place.
- **Room to grow:** a module could become its own app later if needed.

**What we give up**

- All modules are deployed together, even for a small change.
- We can't give extra servers to just one module.
- Inside a module, the layers (Domain, Application, Infrastructure) are folders.
  The compiler won't stop `Domain` from using database code, so we check this
  in code review.