package com.zunico.invoicepos.ai

import com.anthropic.client.AnthropicClient
import com.anthropic.client.okhttp.AnthropicOkHttpClient
import com.anthropic.core.JsonValue
import com.anthropic.errors.AnthropicServiceException
import com.anthropic.errors.AnthropicIoException
import com.anthropic.errors.BadRequestException
import com.anthropic.errors.PermissionDeniedException
import com.anthropic.errors.RateLimitException
import com.anthropic.errors.UnauthorizedException
import com.anthropic.models.beta.AnthropicBeta
import com.anthropic.models.beta.messages.BetaBase64ImageSource
import com.anthropic.models.beta.messages.BetaBase64PdfSource
import com.anthropic.models.beta.messages.BetaContentBlockParam
import com.anthropic.models.beta.messages.BetaImageBlockParam
import com.anthropic.models.beta.messages.BetaJsonOutputFormat
import com.anthropic.models.beta.messages.BetaOutputConfig
import com.anthropic.models.beta.messages.BetaRequestDocumentBlock
import com.anthropic.models.beta.messages.BetaStopReason
import com.anthropic.models.beta.messages.MessageCreateParams
import com.zunico.invoicepos.domain.ExtractedInvoice
import java.time.Duration
import java.util.Base64

/** One uploaded page: a JPEG/PNG image, or a whole PDF document. */
sealed class PageInput {
    class Image(val bytes: ByteArray, val mediaType: String = "image/jpeg") : PageInput()
    class Pdf(val bytes: ByteArray) : PageInput()
}

class AiException(val kind: Kind, message: String, cause: Throwable? = null) : Exception(message, cause) {
    enum class Kind { NO_KEY, AUTH, RATE_LIMIT, NETWORK, REFUSED, TRUNCATED, BAD_REPLY, SERVER, BAD_SCHEMA }
}

data class AiResult(val invoice: ExtractedInvoice, val rawJson: String, val model: String)

/**
 * Real multimodal extraction with Claude through the official Anthropic SDK. The key is supplied
 * by the user at run time (Settings); it is never compiled into the app.
 */
class ClaudeInvoiceExtractor(private val apiKey: String, private val model: String) {

    private fun client(): AnthropicClient = AnthropicOkHttpClient.builder()
        .apiKey(apiKey)
        .timeout(Duration.ofMinutes(6))
        .maxRetries(2)
        .build()

    /**
     * Reads the invoice. All pages go in one request. If the reply is cut off (output limit)
     * and there are several uploaded files, each file is read in its own smaller request and
     * the results are merged. An unreadable (invalid JSON) reply is retried once.
     */
    fun extract(pages: List<PageInput>): AiResult {
        if (apiKey.isBlank()) throw AiException(AiException.Kind.NO_KEY, "No API key set")
        SchemaValidator.requireValid(ExtractionSchema.schema)
        return try {
            sendWithRetry(buildParams(pages))
        } catch (e: AiException) {
            if (e.kind != AiException.Kind.TRUNCATED || pages.size < 2) throw e
            val parts = pages.mapIndexed { i, p -> i to sendWithRetry(buildParams(listOf(p), firstPage = i + 1, totalUploaded = pages.size)) }
            ExtractionMerge.merge(parts)
        }
    }

    private fun sendWithRetry(params: MessageCreateParams): AiResult = try {
        send(params)
    } catch (e: AiException) {
        if (e.kind != AiException.Kind.BAD_REPLY) throw e
        send(params)
    }

    /** Builds the Messages request: pages in order, strict JSON schema output, high effort. */
    fun buildParams(pages: List<PageInput>, firstPage: Int = 1, totalUploaded: Int = pages.size): MessageCreateParams {
        require(pages.isNotEmpty()) { "No pages" }

        val blocks = mutableListOf<BetaContentBlockParam>()
        pages.forEachIndexed { i, p ->
            blocks += BetaContentBlockParam.ofText("Page ${firstPage + i} of $totalUploaded uploaded:")
            when (p) {
                is PageInput.Image -> blocks += BetaContentBlockParam.ofImage(
                    BetaImageBlockParam.builder().source(
                        BetaBase64ImageSource.builder()
                            .mediaType(BetaBase64ImageSource.MediaType.of(p.mediaType))
                            .data(Base64.getEncoder().encodeToString(p.bytes))
                            .build(),
                    ).build(),
                )
                is PageInput.Pdf -> blocks += BetaContentBlockParam.ofDocument(
                    BetaRequestDocumentBlock.builder().source(
                        BetaBase64PdfSource.builder().data(Base64.getEncoder().encodeToString(p.bytes)).build(),
                    ).build(),
                )
            }
        }
        blocks += BetaContentBlockParam.ofText(
            if (pages.size == totalUploaded) ExtractionSchema.USER_PROMPT
            else "Extract only this page (page $firstPage of $totalUploaded uploaded pages of one invoice) into the JSON schema. " +
                "Set source_page to $firstPage for every row. Fill header and totals only if printed on this page.",
        )

        val schemaBuilder = BetaJsonOutputFormat.Schema.builder()
        val plain = ExtractionSchema.toPlain(ExtractionSchema.schema) as Map<*, *>
        plain.forEach { (k, v) -> schemaBuilder.putAdditionalProperty(k as String, JsonValue.from(v)) }

        val params = MessageCreateParams.builder()
            .model(model)
            .maxTokens(32000L)
            .system(ExtractionSchema.SYSTEM_PROMPT)
            .addUserMessageOfContentBlockParams(blocks)
            .outputConfig(
                BetaOutputConfig.builder()
                    .effort(BetaOutputConfig.Effort.HIGH)
                    .format(BetaJsonOutputFormat.builder().schema(schemaBuilder.build()).build())
                    .build(),
            )
            // Server-side fallback if the model declines; routed by refusal category.
            .addBeta(AnthropicBeta.SERVER_SIDE_FALLBACK_2026_07_01)
            .fallbacksDefault()
            .build()
        return params
    }

    private fun send(params: MessageCreateParams): AiResult {
        val message = try {
            client().beta().messages().create(params)
        } catch (e: UnauthorizedException) {
            throw AiException(AiException.Kind.AUTH, "API key rejected", e)
        } catch (e: PermissionDeniedException) {
            throw AiException(AiException.Kind.AUTH, "API key has no access to this model", e)
        } catch (e: RateLimitException) {
            throw AiException(AiException.Kind.RATE_LIMIT, "Rate limited, try again shortly", e)
        } catch (e: BadRequestException) {
            // The server's message (no request data, no key) is kept so the cause can be seen.
            throw AiException(AiException.Kind.SERVER, "Request rejected (400): ${e.message}", e)
        } catch (e: AnthropicServiceException) {
            throw AiException(AiException.Kind.SERVER, "AI service error ${e.statusCode()}: ${e.message}", e)
        } catch (e: AnthropicIoException) {
            throw AiException(AiException.Kind.NETWORK, "No connection to AI service", e)
        }

        val stop = message.stopReason().orElse(null)
        if (stop == BetaStopReason.REFUSAL) throw AiException(AiException.Kind.REFUSED, "The AI declined to read this document")
        if (stop == BetaStopReason.MAX_TOKENS) throw AiException(AiException.Kind.TRUNCATED, "AI reply was cut off (output limit)")

        val text = message.content().mapNotNull { it.text().orElse(null)?.text() }.joinToString("")
        if (text.isBlank()) throw AiException(AiException.Kind.BAD_REPLY, "AI reply was empty")
        val parsed = try {
            ExtractionSchema.parse(text)
        } catch (e: Exception) {
            throw AiException(AiException.Kind.BAD_REPLY, "AI reply could not be read: ${e.message}", e)
        }
        return AiResult(parsed, text, message.model().asString())
    }

    /** Cheap call used by Settings → Test connection. */
    fun ping(): String {
        val msg = try {
            client().beta().messages().create(
                MessageCreateParams.builder().model(model).maxTokens(64L)
                    .outputConfig(BetaOutputConfig.builder().effort(BetaOutputConfig.Effort.LOW).build())
                    .addUserMessage("Reply with the single word OK.").build(),
            )
        } catch (e: UnauthorizedException) {
            throw AiException(AiException.Kind.AUTH, "API key rejected", e)
        } catch (e: AnthropicServiceException) {
            throw AiException(AiException.Kind.SERVER, "AI service error ${e.statusCode()}: ${e.message}", e)
        } catch (e: AnthropicIoException) {
            throw AiException(AiException.Kind.NETWORK, "No connection to AI service", e)
        }
        return msg.model().asString()
    }
}
