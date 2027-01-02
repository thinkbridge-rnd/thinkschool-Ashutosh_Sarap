@description('Name of the Service Bus namespace (globally unique)')
param namespaceName string

@description('Location of the namespace')
param location string = resourceGroup().location

@description('Tags applied to the namespace')
param tags object = {}

@description('Principal id of the managed identity the API runs as; it publishes and consumes')
param apiPrincipalId string

@description('Optional: user or app that also gets send/receive access, for local development')
param developerPrincipalId string = ''

@description('Principal type of developerPrincipalId')
param developerPrincipalType string = 'User'

var topicName = 'quote-events'
var subscriptionNames = [
  'email-subscription'
  'analytics-subscription'
]

// Built-in roles: Azure Service Bus Data Sender and Azure Service Bus Data Receiver
var dataRoleIds = [
  '69a216fc-b8fb-44d8-bc22-1f3c2cd27a39'
  '4f6d3b9b-027b-4f4c-9142-0e5a2a2247e0'
]

resource serviceBusNamespace 'Microsoft.ServiceBus/namespaces@2024-01-01' = {
  name: namespaceName
  location: location
  tags: tags
  // Topics need at least Standard
  sku: {
    name: 'Standard'
    tier: 'Standard'
  }
  properties: {
    // Entra ID only: connection strings (SAS keys) do not work on this namespace
    disableLocalAuth: true
    minimumTlsVersion: '1.2'
  }
}

resource topic 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  parent: serviceBusNamespace
  name: topicName
  properties: {
    defaultMessageTimeToLive: 'P14D'
    // Off on purpose: it only covers a time window, and consumers deduplicate in SQL.
    // It cannot be changed after the topic is created.
    requiresDuplicateDetection: false
  }
}

// Without a rule of its own, each subscription gets the default one that accepts every message
resource subscriptions 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = [
  for name in subscriptionNames: {
    parent: topic
    name: name
    properties: {
      // The fifth failed delivery moves the message to this subscription's dead-letter queue
      maxDeliveryCount: 5
      // The processor renews the lock while a handler is still running
      lockDuration: 'PT1M'
      defaultMessageTimeToLive: 'P14D'
      deadLetteringOnMessageExpiration: true
      deadLetteringOnFilterEvaluationExceptions: true
      requiresSession: false
    }
  }
]

// Scoped to the topic, which includes its subscriptions, rather than to the whole namespace
resource apiRoles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for roleId in dataRoleIds: {
    scope: topic
    name: guid(topic.id, apiPrincipalId, roleId)
    properties: {
      principalId: apiPrincipalId
      principalType: 'ServicePrincipal'
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleId)
    }
  }
]

resource developerRoles 'Microsoft.Authorization/roleAssignments@2022-04-01' = [
  for roleId in dataRoleIds: if (!empty(developerPrincipalId)) {
    scope: topic
    name: guid(topic.id, developerPrincipalId, roleId)
    properties: {
      principalId: developerPrincipalId
      principalType: developerPrincipalType
      roleDefinitionId: subscriptionResourceId('Microsoft.Authorization/roleDefinitions', roleId)
    }
  }
]

output fullyQualifiedNamespace string = '${serviceBusNamespace.name}.servicebus.windows.net'
output topicName string = topic.name
output emailSubscriptionName string = subscriptionNames[0]
output analyticsSubscriptionName string = subscriptionNames[1]
