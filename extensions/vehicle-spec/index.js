// vehicle-spec: the class-generic vehicle specification. JSON Schemas, class registry, component and modifier tables, build
// records and the per-class dynamics interface for car, motorcycle, bicycle, boat, helicopter, plane, bus and rail.
// Engine-free and dependency-free; the schemas under ./schemas also work with ajv or Python jsonschema. See docs/vehicle_class_spec.md.
export { createSchemaValidator } from './json-schema.js';
export { SCHEMAS } from './schemas.js';
export { CLASSES, COMPONENT_SETS, MODIFIERS } from './data.js';
export {
  CLASS_IDS, classInfo, componentsFor, componentIds, findComponent, parseComponentKey, componentKey, damageOf, biasOf, stageOf, stagesOfCondition, healthOf,
} from './components.js';
export { evalCurve, evaluateParams, resolveUpgrades, diffParams, modifierTable, upgradeCategories, paramNames } from './evaluate.js';
export {
  SCHEMA_IDS, schemaFor, validateSchema, validateClasses, validateComponentSet, validateModifiers, validatePlatform, validateVehicleDefinition,
  validateSeats, validateBuild, validateDynamics, validateTraceability, checkCurve,
} from './validate.js';
export {
  BUILD_SCHEMA, CURRENT_BUILD_VERSION, BUILD_EVENTS, FIDELITY_LEVELS, MIGRATIONS, createBuild, migrateBuild, resetCondition, previewBuild, instancesOf, createGarageApi,
} from './builds.js';
export {
  COMMON_METHODS, CLASS_INTERFACE, TRACK_PROVIDER_METHODS, factoryName, interfaceFor, missingMethods, assertDynamics, validateControls, neutralControls,
} from './interface.js';
export { createRailDynamicsStub } from './rail-stub.js';
