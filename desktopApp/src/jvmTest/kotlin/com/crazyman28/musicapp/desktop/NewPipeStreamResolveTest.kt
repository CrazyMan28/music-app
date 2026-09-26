package com.crazyman28.musicapp.desktop

import org.schabi.newpipe.extractor.utils.JavaScript
import kotlin.test.Test
import kotlin.test.assertEquals

/**
 * NewPipeExtractor decrypts some YouTube audio URLs with Mozilla Rhino. The packaged Windows
 * JRE must include jdk.dynalink (see desktopApp nativeDistributions.modules) or those downloads
 * fail with NoClassDefFoundError while songs that skip cipher still work.
 */
class NewPipeStreamResolveTest {

    @Test
    fun newPipeJavascriptEngineRuns() {
        val result = JavaScript.run(
            "function f(a, b){ return a + b; }",
            "f",
            "sig",
            "ok",
        )
        assertEquals("sigok", result)
    }
}
