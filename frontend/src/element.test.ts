import { expect, it } from 'vitest'
import { camelize, capitalize, createApp } from 'vue'
import { parse, type SFCTemplateBlock } from 'vue/compiler-sfc'
import ElementPlus from './element'

const views = import.meta.glob<string>('./**/*.vue', { query: '?raw', import: 'default', eager: true })
type Children = NonNullable<SFCTemplateBlock['ast']>['children']

it('registers the Element Plus components and directives used across all routes', () => {
  const app = createApp({}).use(ElementPlus)
  const components = new Set<string>()
  function visit(nodes: Children) {
    for (const node of nodes) {
      if (!('tag' in node)) continue
      const name = capitalize(camelize(node.tag))
      if (/^El[A-Z]/.test(name)) components.add(name)
      for (const prop of node.props) {
        if ('rawName' in prop && ['loading', 'infinite-scroll', 'popover'].includes(prop.name)) {
          expect(app.directive(prop.name), prop.rawName).toBeDefined()
        }
      }
      visit(node.children)
    }
  }
  for (const [filename, source] of Object.entries(views)) {
    const { descriptor, errors } = parse(source, { filename })
    expect(errors, filename).toEqual([])
    if (descriptor.template?.ast) visit(descriptor.template.ast.children)
  }
  expect(components.has('ElButton')).toBe(true)
  for (const name of components) expect(app.component(name), name).toBeDefined()
  expect(app.config.globalProperties.$message).toBeTypeOf('function')
  expect(app.config.globalProperties.$confirm).toBeTypeOf('function')
})
