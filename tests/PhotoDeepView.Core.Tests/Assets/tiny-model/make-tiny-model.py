"""Fabrique deux minuscules modèles GGUF aux poids aléatoires (texte + module de vision), pour tester le moteur intégré
sans télécharger un vrai modèle. Ils n'écrivent que du charabia.   pip install gguf numpy ; python make-tiny-model.py"""
import os
import numpy as np
import gguf

here = os.path.dirname(os.path.abspath(__file__))
rng = np.random.default_rng(1)
DIM, HEADS, FF, CTX = 32, 2, 64, 16384


def bytes_to_unicode():
    bs = list(range(33, 127)) + list(range(161, 173)) + list(range(174, 256))
    cs, n = bs[:], 0
    for b in range(256):
        if b not in bs:
            bs.append(b)
            cs.append(256 + n)
            n += 1
    return [chr(c) for _, c in sorted(zip(bs, cs))]


tokens = bytes_to_unicode() + ["<|im_start|>", "<|im_end|>", "ĠĠ"]
types = [gguf.TokenType.NORMAL] * 256 + [gguf.TokenType.CONTROL] * 2 + [gguf.TokenType.NORMAL]
V = len(tokens)


def t(*shape, scale=0.1):
    return (rng.standard_normal(shape) * scale).astype(np.float32)


w = gguf.GGUFWriter(os.path.join(here, "tiny-text.gguf"), "llama")
w.add_name("tiny")
w.add_context_length(CTX)
w.add_embedding_length(DIM)
w.add_block_count(1)
w.add_feed_forward_length(FF)
w.add_head_count(HEADS)
w.add_head_count_kv(HEADS)
w.add_layer_norm_rms_eps(1e-5)
w.add_rope_dimension_count(DIM // HEADS)
w.add_vocab_size(V)
w.add_tokenizer_model("gpt2")
w.add_tokenizer_pre("gpt-2")
w.add_token_list(tokens)
w.add_token_types(types)
w.add_token_merges(["Ġ Ġ"])
w.add_bos_token_id(256)
w.add_eos_token_id(257)
w.add_add_bos_token(False)
w.add_chat_template("{% for m in messages %}<|im_start|>{{ m.role }}\n{{ m.content }}<|im_end|>\n{% endfor %}<|im_start|>assistant\n")
w.add_tensor("token_embd.weight", t(V, DIM))
w.add_tensor("output_norm.weight", np.ones(DIM, np.float32))
w.add_tensor("output.weight", t(V, DIM))
b = "blk.0."
w.add_tensor(b + "attn_norm.weight", np.ones(DIM, np.float32))
w.add_tensor(b + "ffn_norm.weight", np.ones(DIM, np.float32))
for n in ("attn_q", "attn_k", "attn_v", "attn_output"):
    w.add_tensor(b + n + ".weight", t(DIM, DIM))
w.add_tensor(b + "ffn_gate.weight", t(FF, DIM))
w.add_tensor(b + "ffn_up.weight", t(FF, DIM))
w.add_tensor(b + "ffn_down.weight", t(DIM, FF))
w.write_header_to_file(); w.write_kv_data_to_file(); w.write_tensors_to_file(); w.close()

# Module de vision de type LLaVA : images de 56 x 56, carreaux de 14.
v = gguf.GGUFWriter(os.path.join(here, "tiny-vision.gguf"), "clip")
v.add_name("tiny-vision")
v.add_bool("clip.has_vision_encoder", True)
v.add_string("clip.projector_type", "mlp")
v.add_bool("clip.use_gelu", True)
v.add_uint32("clip.vision.image_size", 56)
v.add_uint32("clip.vision.patch_size", 14)
v.add_uint32("clip.vision.embedding_length", DIM)
v.add_uint32("clip.vision.feed_forward_length", FF)
v.add_uint32("clip.vision.projection_dim", DIM)
v.add_uint32("clip.vision.attention.head_count", HEADS)
v.add_uint32("clip.vision.block_count", 1)
v.add_float32("clip.vision.attention.layer_norm_epsilon", 1e-5)
v.add_array("clip.vision.image_mean", [0.5, 0.5, 0.5])
v.add_array("clip.vision.image_std", [0.5, 0.5, 0.5])
v.add_tensor("v.class_embd", t(DIM))
v.add_tensor("v.patch_embd.weight", t(DIM, 3, 14, 14))
v.add_tensor("v.position_embd.weight", t(17, DIM))
for n in ("v.pre_ln", "v.blk.0.ln1", "v.blk.0.ln2"):
    v.add_tensor(n + ".weight", np.ones(DIM, np.float32))
    v.add_tensor(n + ".bias", np.zeros(DIM, np.float32))
for n in ("attn_q", "attn_k", "attn_v", "attn_out"):
    v.add_tensor(f"v.blk.0.{n}.weight", t(DIM, DIM))
    v.add_tensor(f"v.blk.0.{n}.bias", np.zeros(DIM, np.float32))
v.add_tensor("v.blk.0.ffn_down.weight", t(FF, DIM))
v.add_tensor("v.blk.0.ffn_down.bias", np.zeros(FF, np.float32))
v.add_tensor("v.blk.0.ffn_up.weight", t(DIM, FF))
v.add_tensor("v.blk.0.ffn_up.bias", np.zeros(DIM, np.float32))
v.add_tensor("mm.0.weight", t(DIM, DIM))
v.add_tensor("mm.0.bias", np.zeros(DIM, np.float32))
v.add_tensor("mm.2.weight", t(DIM, DIM))
v.add_tensor("mm.2.bias", np.zeros(DIM, np.float32))
v.write_header_to_file(); v.write_kv_data_to_file(); v.write_tensors_to_file(); v.close()
