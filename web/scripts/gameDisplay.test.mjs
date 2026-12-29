import { test } from 'node:test'
import assert from 'node:assert/strict'
import { gameDisplay } from '../src/gameDisplay.ts'

test('header follows the running mode, with the child worker taking precedence', () => {
  assert.equal(gameDisplay(false, false).mode, 'display.local')
  assert.equal(gameDisplay(false, true).mode, 'display.cloud')
  assert.equal(gameDisplay(true, false).mode, 'display.session')
  assert.equal(gameDisplay(true, true).mode, 'display.session')
})

test('missing, minimized and invalid dimensions remain pending without an alert', () => {
  for (const size of [null, undefined, { width: 0, height: 0 }, { width: -1, height: 720 }, { width: 1280, height: NaN }]) {
    const display = gameDisplay(false, true, size)
    assert.equal(display.warning, '')
    assert.equal(display.resolution, '')
  }
})

test('allow up to two pixels of height rounding while keeping the minimum size strict in all modes', () => {
  for (const [child, cloud] of [[true, false], [false, true], [false, false]]) {
    for (const [width, height, expected] of [[1280, 720, ''], [1920, 1080, ''], [2560, 1440, ''],
      [2021, 1137, ''], [1366, 768, ''], [1281, 720, ''], [1920, 1079, ''], [1920, 1081, ''],
      [1920, 1078, ''], [1920, 1082, ''], [1920, 1077, 'display.ratio'], [1920, 1083, 'display.ratio'],
      [1366, 770, ''], [1366, 766, 'display.ratio'], [1920, 1200, 'display.ratio'],
      [1278, 720, 'display.small'], [1280, 718, 'display.small'], [1280, 717, 'display.both'],
      [1279, 720, 'display.small'], [1280, 719, 'display.small'], [1024, 576, 'display.small'],
      [1024, 768, 'display.both']]) {
      const display = gameDisplay(child, cloud, { width, height })
      assert.equal(display.warning, expected)
      assert.equal(display.resolution, `${width}×${height}`)
    }
  }
})
