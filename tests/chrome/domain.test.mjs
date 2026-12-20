import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {domain, suggested, ruleFor, displayTime} from '../../extension/domain.js';

test('no background browser access or page injection',()=>{
  const def = JSON.parse(readFileSync(new URL('../../extension/manifest.json',import.meta.url)));
  assert.deepEqual(def.permissions,['activeTab','nativeMessaging']);
  for (const name of ['host_permissions','content_scripts','background','optional_permissions','externally_connectable'])
    assert.equal(def[name],undefined);
  assert.match(def.content_security_policy.extension_pages,/connect-src 'none'/);
  assert.equal(def.incognito,'not_allowed');
  assert.equal(def.action.default_popup,'popup.html');
  for(const [size,file] of Object.entries(def.icons)){
    const bytes=readFileSync(new URL('../../extension/'+file,import.meta.url));
    assert.equal(bytes.readUInt32BE(16),Number(size));
    assert.equal(bytes.readUInt32BE(20),Number(size));
  }
});
test('only canonical DNS names are suggested',()=>{
  assert.equal(suggested('https://www.Science.Example:8443/lesson?q=private#p'),'www.science.example');
  assert.equal(suggested('http://example.com./a'),'example.com');
  for(const url of ['file:///private',undefined,'chrome://settings','chrome-extension://example.org/',
    'https://127.0.0.1','https://localhost','https://[::1]/','about:blank']) assert.equal(suggested(url),'');
  assert.equal(domain(' Example.org. '),'example.org');
  for(const v of ['bad..test','user@example.org','example.org/secret','1.2.3.4','*.example','site.test:80',
    'example.org?token','bad-.site','foo.0x1','-invalid.com','a'.repeat(64)+'.test'])
    assert.equal(domain(v),'');
});
test('specific host suffix exceptions override broad rules and respect label boundaries',()=>{
  const rules={webMode:'approved',approved:['library.example','mail.video.library.example'],
    blocked:['video.library.example']};
  assert.equal(ruleFor('books.library.example',rules),'approved');
  assert.equal(ruleFor('watch.video.library.example',rules),'blocked');
  assert.equal(ruleFor('mail.video.library.example',rules),'approved');
  assert.equal(ruleFor('notlibrary.example',rules),'request');
  assert.equal(ruleFor('other.example',{...rules,webMode:'blocked'}),'open');
});
test('remaining time rounds to the next minute',()=>{
  assert.equal(displayTime(0),'Time used up');
  assert.equal(displayTime(1),'1m left');
  assert.equal(displayTime(3600),'1h left');
  assert.equal(displayTime(3601),'1h 1m left');
});
