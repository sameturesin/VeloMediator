# ADR 0022: When a cached response stops being valid

Status: accepted

## Context

Two errors in `CachingBehavior`, both reproduced:

1. Two servers share a distributed cache. `HybridCache.RemoveByTagAsync` writes a time for the tag there, but a server that has used the tag before keeps its own copy of that time and never asks again. Observed with version 10.11.1 during the 10 seconds of the test, with a local expiration of 1 second. The library tracks it as [dotnet/extensions#7411](https://github.com/dotnet/extensions/issues/7411).
2. A command inside another one is finished before the outer transaction commits. It cleared the cache, and a query on another connection stored the old data again.

## Decision

**Stamps.** Each tag has a random stamp in the cache, kept locally for 5 seconds only. The stamps are part of the key of a response. Invalidating a tag replaces its stamp, so the old responses are not found any more, and expire. Stamps are used only when a distributed cache is registered, because nothing else is shared.

- Random and not a time or a counter: clocks differ, and a counter that was evicted would begin with old numbers again.
- A stamp is read before the handler runs. A change in between leaves the response under the old stamp.
- 5 seconds is fixed. A shorter time means more questions to the distributed cache, a longer one older data.

**The commit.** `ICurrentTransaction` in `VeloMediator.Abstractions` says whether a transaction is open and takes work for the time after its commit. `VeloMediator.EntityFrameworkCore` implements it for the transactions that it begins. While one is open, `CachingBehavior` neither reads nor writes the cache.

- After a rollback or before another attempt, the work is forgotten.
- When nobody knows whether the commit has happened, the work is done. Clearing a cache too often is harmless.
- An error in this work does not repeat the command, and does not stop the other work.

## Limits

- A transaction that the application began itself is not known, so the cache is cleared at the end of the command.
- A distributed cache that is registered with a key (`DistributedCacheServiceKey`) is not recognized. Then there are no stamps.
