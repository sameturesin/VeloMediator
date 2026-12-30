## Release 1.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|------
VMED001 | VeloMediator | Error | Request has no handler
VMED002 | VeloMediator | Error | Request has several handlers
VMED003 | VeloMediator | Error | Handler returns the wrong type
VMED004 | VeloMediator | Error | Request declares several responses
VMED005 | VeloMediator | Error | Handler cannot be registered
VMED006 | VeloMediator | Error | Module class is not valid
VMED007 | VeloMediator | Error | Project has several modules
VMED008 | VeloMediator | Error | Behavior must be a typeof literal
VMED009 | VeloMediator | Error | Behavior has an unsupported shape
VMED010 | VeloMediator | Warning | Handlers without a module
VMED011 | VeloMediator | Warning | Module is not added
VMED012 | VeloMediator | Warning | Behavior applies to no message
VMED013 | VeloMediator | Error | Sent object is not a request
VMED014 | VeloMediator | Error | Singleton uses a scoped service
VMED015 | VeloMediator | Warning | Handler sends another request
VMED016 | VeloMediator | Warning | Requests send each other in a circle
VMED017 | VeloMediator | Warning | Cancellation token is not passed on
VMED018 | VeloMediator | Warning | Query changes data
VMED019 | VeloMediator | Info | Request is never sent
VMED020 | VeloMediator | Error | Behavior cannot reach an internal request
VMED021 | VeloMediator | Error | Published object is not a notification
VMED022 | VeloMediator | Info | Nobody listens to a notification
VMED023 | VeloMediator | Warning | Notification handler is never called
VMED024 | VeloMediator | Error | Message is of several kinds
VMED025 | VeloMediator | Error | Permission is never checked
VMED026 | VeloMediator | Warning | Attribute has no effect
VMED027 | VeloMediator | Error | Message cannot be cached
VMED028 | VeloMediator | Warning | Cache key leaves out a property
VMED029 | VeloMediator | Error | Cache answers before the permission is checked
VMED030 | VeloMediator | Disabled | Command does not say who may use it
VMED031 | VeloMediator | Warning | Failure of a result type is hidden
VMED032 | VeloMediator | Error | Domain event leaves its transaction
VMED033 | VeloMediator | Error | Stored message has no permanent name
VMED034 | VeloMediator | Warning | Outbox message is published directly
VMED035 | VeloMediator | Error | Repeated commands are not recognized
VMED036 | VeloMediator | Error | Module names a handler that cannot be registered
VMED037 | VeloMediator | Info | Generic handler has no types here
VMED038 | VeloMediator | Warning | Stored messages cannot be read any more
VMED039 | VeloMediator | Warning | Form of a stored message is not recorded
VMED040 | VeloMediator | Warning | Stored message has no class any more
VMED041 | VeloMediator | Error | Message cannot be a tool
VMED042 | VeloMediator | Error | Tool does not say who may use it
